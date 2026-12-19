using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.UserData;

internal sealed class SqlServerUserFolderStore<TKey> : IUserFolderStore<TKey>
    where TKey : notnull
{
    private readonly IIdentityDbConnectionProvider<SqlConnection> _connectionProvider;
    private readonly SqlServerUserDataConfig _config;
    private readonly Dictionary<string, IFolderEntityResolver<TKey>> _resolvers;
    private readonly SqlQueries _queries;

    public SqlServerUserFolderStore(
        IIdentityDbConnectionProvider<SqlConnection> connectionProvider,
        SqlServerUserDataConfig config,
        IEnumerable<IFolderEntityResolver<TKey>> resolvers)
    {
        ArgumentNullException.ThrowIfNull(connectionProvider);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(resolvers);
        _connectionProvider = connectionProvider;
        _config = config;
        _resolvers = resolvers.ToDictionary(static resolver => resolver.EntityKind, StringComparer.Ordinal);
        _queries = SqlQueries.Create(config);
    }

    public async Task<FolderContents?> ListAsync(TKey ownerId, Guid? folderId, CancellationToken cancellationToken = default)
    {
        var contents = await ReadAsync(ownerId, folderId, cancellationToken).ConfigureAwait(false);
        if (contents is null || contents.Items.Count == 0)
        {
            return contents;
        }

        var visibleItems = new List<FolderItem>();
        foreach (var item in contents.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await CanReadAsync(ownerId, item.Entity, cancellationToken).ConfigureAwait(false))
            {
                visibleItems.Add(item);
            }
        }

        return contents with { Items = visibleItems };
    }

    public Task<FolderCreationResult> CreateAsync(
        TKey ownerId,
        Guid? parentFolderId,
        string name,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidName(name))
        {
            return Task.FromResult(new FolderCreationResult(UserDataStatus.InvalidInput));
        }

        var owner = _config.ConvertUserKey(ownerId);
        var folderId = Guid.NewGuid();
        var trimmedName = name.Trim();
        return WithOwnerWriteLockAsync(
            owner,
            async (connection, transaction, ownerExists) =>
            {
                if (!ownerExists)
                {
                    return new FolderCreationResult(UserDataStatus.NotFound);
                }

                if (parentFolderId is Guid parent
                    && !await FolderExistsAsync(connection, transaction, owner, parent, cancellationToken).ConfigureAwait(false))
                {
                    return new FolderCreationResult(UserDataStatus.NotFound);
                }

                var written = await connection.ExecuteAsync(new CommandDefinition(
                    _queries.InsertFolderSql,
                    new { Owner = owner, FolderId = folderId, ParentFolderId = parentFolderId, Name = trimmedName },
                    transaction: transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                return written == 0
                    ? new FolderCreationResult(UserDataStatus.NotFound)
                    : new FolderCreationResult(UserDataStatus.Success, folderId);
            },
            cancellationToken);
    }

    public async Task<UserDataStatus> RenameAsync(
        TKey ownerId,
        Guid folderId,
        string name,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsValidName(name))
        {
            return UserDataStatus.InvalidInput;
        }

        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var written = await connection.ExecuteAsync(new CommandDefinition(
                _queries.RenameFolderSql,
                new { Owner = _config.ConvertUserKey(ownerId), FolderId = folderId, Name = name.Trim() },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            return written == 0 ? UserDataStatus.NotFound : UserDataStatus.Success;
        }
    }

    public Task<UserDataStatus> MoveAsync(
        TKey ownerId,
        Guid folderId,
        Guid? parentFolderId,
        CancellationToken cancellationToken = default)
    {
        var owner = _config.ConvertUserKey(ownerId);
        return WithOwnerWriteLockAsync(
            owner,
            async (connection, transaction, ownerExists) =>
            {
                if (!ownerExists
                    || !await FolderExistsAsync(connection, transaction, owner, folderId, cancellationToken).ConfigureAwait(false)
                    || (parentFolderId is Guid parent
                        && !await FolderExistsAsync(connection, transaction, owner, parent, cancellationToken).ConfigureAwait(false)))
                {
                    return UserDataStatus.NotFound;
                }

                if (parentFolderId is Guid targetParent
                    && (targetParent == folderId
                        || await WouldCreateCycleAsync(connection, transaction, owner, folderId, targetParent, cancellationToken).ConfigureAwait(false)))
                {
                    return UserDataStatus.Conflict;
                }

                await connection.ExecuteAsync(new CommandDefinition(
                    _queries.MoveFolderSql,
                    new { Owner = owner, FolderId = folderId, ParentFolderId = parentFolderId },
                    transaction: transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                return UserDataStatus.Success;
            },
            cancellationToken);
    }

    public Task<UserDataStatus> DeleteAsync(TKey ownerId, Guid folderId, CancellationToken cancellationToken = default)
    {
        var owner = _config.ConvertUserKey(ownerId);
        return WithOwnerWriteLockAsync(
            owner,
            async (connection, transaction, ownerExists) =>
            {
                if (!ownerExists
                    || !await FolderExistsAsync(connection, transaction, owner, folderId, cancellationToken).ConfigureAwait(false))
                {
                    return UserDataStatus.NotFound;
                }

                var hasChildren = await connection.QueryFirstOrDefaultAsync<int?>(new CommandDefinition(
                    _queries.HasChildrenSql,
                    new { Owner = owner, FolderId = folderId },
                    transaction: transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                if (hasChildren.HasValue)
                {
                    return UserDataStatus.Conflict;
                }

                var hasItems = await connection.QueryFirstOrDefaultAsync<int?>(new CommandDefinition(
                    _queries.HasItemsSql,
                    new { Owner = owner, FolderId = folderId },
                    transaction: transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                if (hasItems.HasValue)
                {
                    return UserDataStatus.Conflict;
                }

                var removed = await connection.ExecuteAsync(new CommandDefinition(
                    _queries.DeleteFolderSql,
                    new { Owner = owner, FolderId = folderId },
                    transaction: transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                return removed == 0 ? UserDataStatus.NotFound : UserDataStatus.Success;
            },
            cancellationToken);
    }

    public async Task<UserDataStatus> LinkAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference entity,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidReference(entity))
        {
            return UserDataStatus.InvalidInput;
        }

        if (!await CanReadAsync(ownerId, entity, cancellationToken).ConfigureAwait(false))
        {
            return UserDataStatus.NotFound;
        }

        var owner = _config.ConvertUserKey(ownerId);
        return await WithOwnerWriteLockAsync(
            owner,
            async (connection, transaction, ownerExists) =>
            {
                if (!ownerExists
                    || !await FolderExistsAsync(connection, transaction, owner, folderId, cancellationToken).ConfigureAwait(false))
                {
                    return UserDataStatus.NotFound;
                }

                var written = await connection.ExecuteAsync(new CommandDefinition(
                    _queries.LinkItemSql,
                    new
                    {
                        Owner = owner,
                        FolderId = folderId,
                        entity.EntityKind,
                        entity.EntityKey,
                        AddedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                return written == 0 ? UserDataStatus.Conflict : UserDataStatus.Success;
            },
            cancellationToken).ConfigureAwait(false);
    }

    public Task<UserDataStatus> UnlinkAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference entity,
        CancellationToken cancellationToken = default)
        => IsValidReference(entity)
            ? RemoveItemsAsync(ownerId, folderId, entity, cancellationToken)
            : Task.FromResult(UserDataStatus.InvalidInput);

    public Task<UserDataStatus> ClearItemsAsync(TKey ownerId, Guid folderId, CancellationToken cancellationToken = default)
        => RemoveItemsAsync(ownerId, folderId, entity: null, cancellationToken);

    private static bool IsValidName(string? name)
        => !string.IsNullOrWhiteSpace(name) && name.Length <= 200 && !name.Contains('\0', StringComparison.Ordinal);

    private static bool IsValidReference(EntityReference? entity)
        => entity is not null
            && !string.IsNullOrWhiteSpace(entity.EntityKind)
            && entity.EntityKind.Length <= 64
            && !entity.EntityKind.Contains('\0', StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(entity.EntityKey)
            && entity.EntityKey.Length <= 256
            && !entity.EntityKey.Contains('\0', StringComparison.Ordinal);

    private async Task<SqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = _connectionProvider.Provide();
        try
        {
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<T> WithOwnerWriteLockAsync<T>(
        object owner,
        Func<SqlConnection, DbTransaction, bool, Task<T>> action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                // Serialize folder tree mutations per owner before running ancestor or emptiness checks.
                var locked = await connection.QueryFirstOrDefaultAsync<int?>(new CommandDefinition(
                    _queries.LockOwnerSql,
                    new { Owner = owner },
                    transaction: transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                var result = await action.Invoke(connection, transaction, locked.HasValue).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
        }
    }

    private async Task<bool> FolderExistsAsync(
        SqlConnection connection,
        DbTransaction transaction,
        object owner,
        Guid folderId,
        CancellationToken cancellationToken)
    {
        var found = await connection.QueryFirstOrDefaultAsync<int?>(new CommandDefinition(
            _queries.FolderExistsSql,
            new { Owner = owner, FolderId = folderId },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return found.HasValue;
    }

    private async Task<bool> WouldCreateCycleAsync(
        SqlConnection connection,
        DbTransaction transaction,
        object owner,
        Guid folderId,
        Guid targetParentId,
        CancellationToken cancellationToken)
    {
        var found = await connection.QueryFirstOrDefaultAsync<int?>(new CommandDefinition(
            _queries.WouldCreateCycleSql,
            new { Owner = owner, FolderId = folderId, ParentFolderId = targetParentId },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return found.HasValue;
    }

    private Task<UserDataStatus> RemoveItemsAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference? entity,
        CancellationToken cancellationToken)
    {
        var owner = _config.ConvertUserKey(ownerId);
        return WithOwnerWriteLockAsync(
            owner,
            async (connection, transaction, ownerExists) =>
            {
                if (!ownerExists
                    || !await FolderExistsAsync(connection, transaction, owner, folderId, cancellationToken).ConfigureAwait(false))
                {
                    return UserDataStatus.NotFound;
                }

                if (entity is null)
                {
                    await connection.ExecuteAsync(new CommandDefinition(
                        _queries.ClearItemsSql,
                        new { Owner = owner, FolderId = folderId },
                        transaction: transaction,
                        cancellationToken: cancellationToken)).ConfigureAwait(false);
                }
                else
                {
                    await connection.ExecuteAsync(new CommandDefinition(
                        _queries.UnlinkItemSql,
                        new { Owner = owner, FolderId = folderId, entity.EntityKind, entity.EntityKey },
                        transaction: transaction,
                        cancellationToken: cancellationToken)).ConfigureAwait(false);
                }

                return UserDataStatus.Success;
            },
            cancellationToken);
    }

    private ValueTask<bool> CanReadAsync(TKey ownerId, EntityReference entity, CancellationToken cancellationToken)
        => _resolvers.TryGetValue(entity.EntityKind, out var resolver)
            ? resolver.CanReadAsync(ownerId, entity.EntityKey, cancellationToken)
            : ValueTask.FromResult(false);

    private async Task<FolderContents?> ReadAsync(TKey ownerId, Guid? folderId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owner = _config.ConvertUserKey(ownerId);
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                FolderRow? folder = null;
                if (folderId is Guid currentFolderId)
                {
                    folder = await connection.QuerySingleOrDefaultAsync<FolderRow>(new CommandDefinition(
                        _queries.SelectFolderSql,
                        new { Owner = owner, FolderId = currentFolderId },
                        transaction: transaction,
                        cancellationToken: cancellationToken)).ConfigureAwait(false);
                    if (folder is null)
                    {
                        return null;
                    }
                }

                var folders = await ReadChildFoldersAsync(connection, transaction, owner, folderId, cancellationToken)
                    .ConfigureAwait(false);
                var items = folderId is Guid itemFolderId
                    ? await ReadFolderItemsAsync(connection, transaction, owner, itemFolderId, cancellationToken).ConfigureAwait(false)
                    : Array.Empty<FolderItem>();

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new FolderContents(folder?.ToFolder(), folders, items);
            }
        }
    }

    private async Task<IReadOnlyList<UserFolder>> ReadChildFoldersAsync(
        SqlConnection connection,
        DbTransaction transaction,
        object owner,
        Guid? folderId,
        CancellationToken cancellationToken)
    {
        var rows = folderId is Guid parentId
            ? await connection.QueryAsync<FolderRow>(new CommandDefinition(
                _queries.SelectChildFoldersSql,
                new { Owner = owner, FolderId = parentId },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false)
            : await connection.QueryAsync<FolderRow>(new CommandDefinition(
                _queries.SelectRootFoldersSql,
                new { Owner = owner },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(static r => r.ToFolder()).ToArray();
    }

    private async Task<IReadOnlyList<FolderItem>> ReadFolderItemsAsync(
        SqlConnection connection,
        DbTransaction transaction,
        object owner,
        Guid folderId,
        CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<ItemRow>(new CommandDefinition(
            _queries.SelectItemsSql,
            new { Owner = owner, FolderId = folderId },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(static r => r.ToItem()).ToArray();
    }

    private sealed record FolderRow(Guid FolderId, Guid? ParentFolderId, string Name)
    {
        internal UserFolder ToFolder() => new(FolderId, ParentFolderId, Name);
    }

    private sealed record ItemRow(string EntityKind, string EntityKey, long AddedAt)
    {
        internal FolderItem ToItem() => new(new EntityReference(EntityKind, EntityKey), DateTimeOffset.FromUnixTimeMilliseconds(AddedAt));
    }

    private sealed record SqlQueries(
        string LockOwnerSql,
        string FolderExistsSql,
        string InsertFolderSql,
        string RenameFolderSql,
        string MoveFolderSql,
        string HasChildrenSql,
        string HasItemsSql,
        string DeleteFolderSql,
        string LinkItemSql,
        string ClearItemsSql,
        string UnlinkItemSql,
        string WouldCreateCycleSql,
        string SelectFolderSql,
        string SelectChildFoldersSql,
        string SelectRootFoldersSql,
        string SelectItemsSql)
    {
        internal static SqlQueries Create(SqlServerUserDataConfig config) =>
            new(
                LockOwnerSql: $"SELECT 1 FROM {config.UsersTable} WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE [Id] = @Owner;",
                FolderExistsSql: $"SELECT TOP (1) 1 FROM {config.FoldersTable} WHERE [OwnerUserId] = @Owner AND [FolderId] = @FolderId;",
                InsertFolderSql: $"INSERT INTO {config.FoldersTable} ([OwnerUserId], [FolderId], [ParentFolderId], [Name]) VALUES (@Owner, @FolderId, @ParentFolderId, @Name);",
                RenameFolderSql: $"UPDATE {config.FoldersTable} SET [Name] = @Name WHERE [OwnerUserId] = @Owner AND [FolderId] = @FolderId;",
                MoveFolderSql: $"UPDATE {config.FoldersTable} SET [ParentFolderId] = @ParentFolderId WHERE [OwnerUserId] = @Owner AND [FolderId] = @FolderId;",
                HasChildrenSql: $"SELECT TOP (1) 1 FROM {config.FoldersTable} WHERE [OwnerUserId] = @Owner AND [ParentFolderId] = @FolderId;",
                HasItemsSql: $"SELECT TOP (1) 1 FROM {config.FolderItemsTable} WHERE [OwnerUserId] = @Owner AND [FolderId] = @FolderId;",
                DeleteFolderSql: $"DELETE FROM {config.FoldersTable} WHERE [OwnerUserId] = @Owner AND [FolderId] = @FolderId;",
                LinkItemSql: BuildLinkItemSql(config.FolderItemsTable),
                ClearItemsSql: $"DELETE FROM {config.FolderItemsTable} WHERE [OwnerUserId] = @Owner AND [FolderId] = @FolderId;",
                UnlinkItemSql: $"DELETE FROM {config.FolderItemsTable} WHERE [OwnerUserId] = @Owner AND [FolderId] = @FolderId AND [EntityKind] = @EntityKind AND [EntityKey] = @EntityKey;",
                WouldCreateCycleSql: BuildCycleSql(config.FoldersTable),
                SelectFolderSql: $"SELECT [FolderId], [ParentFolderId], [Name] FROM {config.FoldersTable} WHERE [OwnerUserId] = @Owner AND [FolderId] = @FolderId;",
                SelectChildFoldersSql: $"SELECT [FolderId], [ParentFolderId], [Name] FROM {config.FoldersTable} WHERE [OwnerUserId] = @Owner AND [ParentFolderId] = @FolderId ORDER BY [Name], [FolderId];",
                SelectRootFoldersSql: $"SELECT [FolderId], [ParentFolderId], [Name] FROM {config.FoldersTable} WHERE [OwnerUserId] = @Owner AND [ParentFolderId] IS NULL ORDER BY [Name], [FolderId];",
                SelectItemsSql: $"SELECT [EntityKind], [EntityKey], [AddedAt] FROM {config.FolderItemsTable} WHERE [OwnerUserId] = @Owner AND [FolderId] = @FolderId ORDER BY [AddedAt], [EntityKind], [EntityKey];");

        private static string BuildLinkItemSql(string itemsTable) =>
            $"""
            INSERT INTO {itemsTable} ([OwnerUserId], [FolderId], [EntityKind], [EntityKey], [AddedAt])
            SELECT @Owner, @FolderId, @EntityKind, @EntityKey, @AddedAt
            WHERE NOT EXISTS (
                SELECT 1 FROM {itemsTable}
                WHERE [OwnerUserId] = @Owner
                  AND [FolderId] = @FolderId
                  AND [EntityKind] = @EntityKind
                  AND [EntityKey] = @EntityKey);
            """;

        private static string BuildCycleSql(string foldersTable) =>
            $"""
            WITH [ancestors] ([FolderId]) AS (
                SELECT [ParentFolderId]
                FROM {foldersTable}
                WHERE [OwnerUserId] = @Owner AND [FolderId] = @ParentFolderId AND [ParentFolderId] IS NOT NULL
                UNION ALL
                SELECT f.[ParentFolderId]
                FROM {foldersTable} f
                INNER JOIN [ancestors] a ON a.[FolderId] = f.[FolderId]
                WHERE f.[OwnerUserId] = @Owner AND f.[ParentFolderId] IS NOT NULL
            )
            SELECT TOP (1) 1 FROM [ancestors] WHERE [FolderId] = @FolderId
            OPTION (MAXRECURSION 1000);
            """;
    }
}
