using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.UserData;

internal sealed class SqliteUserFolderStore<TKey>(
    IIdentityDbConnectionProvider<SqliteConnection> connectionProvider,
    IEnumerable<IFolderEntityResolver<TKey>> resolvers) : IUserFolderStore<TKey>
    where TKey : notnull
{
    private readonly Dictionary<string, IFolderEntityResolver<TKey>> _resolvers =
        resolvers.ToDictionary(static resolver => resolver.EntityKind, StringComparer.Ordinal);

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

    public async Task<FolderCreationResult> CreateAsync(
        TKey ownerId,
        Guid? parentFolderId,
        string name,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidName(name))
        {
            return new(UserDataStatus.InvalidInput);
        }

        const string sql = """
            INSERT INTO identity_user_folders (OwnerUserId, FolderId, ParentFolderId, Name)
            SELECT u.Id, @FolderId, @ParentFolderId, @Name FROM aspnetusers u WHERE u.Id = @Owner
              AND (@ParentFolderId IS NULL OR EXISTS (
                  SELECT 1 FROM identity_user_folders WHERE OwnerUserId = u.Id AND FolderId = @ParentFolderId))
            """;
        var folderId = Guid.NewGuid();
        var written = await ExecuteAsync(
            sql,
            new
            {
                Owner = SqliteUserDataConnection.UserKey(ownerId),
                FolderId = FormatId(folderId),
                ParentFolderId = FormatId(parentFolderId),
                Name = name.Trim(),
            },
            cancellationToken).ConfigureAwait(false);
        return written == 0 ? new(UserDataStatus.NotFound) : new(UserDataStatus.Success, folderId);
    }

    public async Task<UserDataStatus> RenameAsync(
        TKey ownerId,
        Guid folderId,
        string name,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidName(name))
        {
            return UserDataStatus.InvalidInput;
        }

        const string sql = "UPDATE identity_user_folders SET Name = @Name WHERE OwnerUserId = @Owner AND FolderId = @FolderId";
        var written = await ExecuteAsync(
            sql,
            new { Owner = SqliteUserDataConnection.UserKey(ownerId), FolderId = FormatId(folderId), Name = name.Trim() },
            cancellationToken).ConfigureAwait(false);
        return ToStatus(written);
    }

    public Task<UserDataStatus> MoveAsync(
        TKey ownerId,
        Guid folderId,
        Guid? parentFolderId,
        CancellationToken cancellationToken = default)
        => WithWriterAsync(
            async (connection, transaction) =>
            {
                var owner = SqliteUserDataConnection.UserKey(ownerId);
                if (!await FolderExistsAsync(connection, transaction, owner, folderId, cancellationToken).ConfigureAwait(false)
                    || (parentFolderId is Guid parent
                        && !await FolderExistsAsync(connection, transaction, owner, parent, cancellationToken).ConfigureAwait(false)))
                {
                    return UserDataStatus.NotFound;
                }

                var args = new { Owner = owner, FolderId = FormatId(folderId), ParentFolderId = FormatId(parentFolderId) };
                const string cycle = """
                    WITH RECURSIVE ancestors(FolderId) AS (
                        SELECT @ParentFolderId
                        UNION
                        SELECT f.ParentFolderId FROM identity_user_folders f
                        JOIN ancestors a ON a.FolderId = f.FolderId
                        WHERE f.OwnerUserId = @Owner AND f.ParentFolderId IS NOT NULL
                    )
                    SELECT EXISTS (SELECT 1 FROM ancestors WHERE FolderId = @FolderId)
                    """;
                if (parentFolderId is not null && await connection.ExecuteScalarAsync<bool>(
                    new CommandDefinition(cycle, args, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false))
                {
                    return UserDataStatus.Conflict;
                }

                const string update = """
                    UPDATE identity_user_folders SET ParentFolderId = @ParentFolderId
                    WHERE OwnerUserId = @Owner AND FolderId = @FolderId
                    """;
                await connection.ExecuteAsync(new CommandDefinition(update, args, transaction, cancellationToken: cancellationToken))
                    .ConfigureAwait(false);
                return UserDataStatus.Success;
            },
            cancellationToken);

    public Task<UserDataStatus> DeleteAsync(TKey ownerId, Guid folderId, CancellationToken cancellationToken = default)
        => WithWriterAsync(
            async (connection, transaction) =>
            {
                var owner = SqliteUserDataConnection.UserKey(ownerId);
                const string sql = """
                    DELETE FROM identity_user_folders
                    WHERE OwnerUserId = @Owner AND FolderId = @FolderId
                      AND NOT EXISTS (
                          SELECT 1 FROM identity_user_folders WHERE OwnerUserId = @Owner AND ParentFolderId = @FolderId)
                      AND NOT EXISTS (
                          SELECT 1 FROM identity_folder_items WHERE OwnerUserId = @Owner AND FolderId = @FolderId)
                    """;
                var removed = await connection.ExecuteAsync(new CommandDefinition(
                    sql, new { Owner = owner, FolderId = FormatId(folderId) }, transaction, cancellationToken: cancellationToken))
                    .ConfigureAwait(false);
                if (removed != 0)
                {
                    return UserDataStatus.Success;
                }

                return await FolderExistsAsync(connection, transaction, owner, folderId, cancellationToken).ConfigureAwait(false)
                    ? UserDataStatus.Conflict
                    : UserDataStatus.NotFound;
            },
            cancellationToken);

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

        return await WithWriterAsync(
            async (connection, transaction) =>
            {
                var owner = SqliteUserDataConnection.UserKey(ownerId);
                if (!await FolderExistsAsync(connection, transaction, owner, folderId, cancellationToken).ConfigureAwait(false))
                {
                    return UserDataStatus.NotFound;
                }

                const string sql = """
                    INSERT INTO identity_folder_items (OwnerUserId, FolderId, EntityKind, EntityKey, AddedAt)
                    VALUES (@Owner, @FolderId, @EntityKind, @EntityKey, @AddedAt)
                    ON CONFLICT (OwnerUserId, FolderId, EntityKind, EntityKey) DO NOTHING
                    """;
                var written = await connection.ExecuteAsync(new CommandDefinition(
                    sql,
                    new
                    {
                        Owner = owner,
                        FolderId = FormatId(folderId),
                        entity.EntityKind,
                        entity.EntityKey,
                        AddedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    },
                    transaction,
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

    private static string? FormatId(Guid? folderId) => folderId?.ToString("D");

    private static UserDataStatus ToStatus(int written) => written == 0 ? UserDataStatus.NotFound : UserDataStatus.Success;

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

    private static Task<bool> FolderExistsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        object owner,
        Guid folderId,
        CancellationToken cancellationToken)
    {
        const string sql = "SELECT EXISTS (SELECT 1 FROM identity_user_folders WHERE OwnerUserId = @Owner AND FolderId = @FolderId)";
        return connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            sql, new { Owner = owner, FolderId = FormatId(folderId) }, transaction, cancellationToken: cancellationToken));
    }

    private Task<UserDataStatus> RemoveItemsAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference? entity,
        CancellationToken cancellationToken)
        => WithWriterAsync(
            async (connection, transaction) =>
            {
                var owner = SqliteUserDataConnection.UserKey(ownerId);
                if (!await FolderExistsAsync(connection, transaction, owner, folderId, cancellationToken).ConfigureAwait(false))
                {
                    return UserDataStatus.NotFound;
                }

                const string sql = """
                    DELETE FROM identity_folder_items WHERE OwnerUserId = @Owner AND FolderId = @FolderId
                      AND (@EntityKind IS NULL OR (EntityKind = @EntityKind AND EntityKey = @EntityKey))
                    """;
                await connection.ExecuteAsync(new CommandDefinition(
                    sql,
                    new { Owner = owner, FolderId = FormatId(folderId), EntityKind = entity?.EntityKind, EntityKey = entity?.EntityKey },
                    transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                return UserDataStatus.Success;
            },
            cancellationToken);

    private ValueTask<bool> CanReadAsync(TKey ownerId, EntityReference entity, CancellationToken cancellationToken)
        => _resolvers.TryGetValue(entity.EntityKind, out var resolver)
            ? resolver.CanReadAsync(ownerId, entity.EntityKey, cancellationToken)
            : ValueTask.FromResult(false);

    private async Task<FolderContents?> ReadAsync(TKey ownerId, Guid? folderId, CancellationToken cancellationToken)
    {
        var connection = await SqliteUserDataConnection.OpenAsync(connectionProvider, cancellationToken).ConfigureAwait(false);
        await using var disposeConnection = connection.ConfigureAwait(false);
        var transaction = connection.BeginTransaction(deferred: true);
        await using var disposeTransaction = transaction.ConfigureAwait(false);
        var args = new { Owner = SqliteUserDataConnection.UserKey(ownerId), FolderId = FormatId(folderId) };
        FolderRow? folder = null;
        if (folderId is not null)
        {
            const string select = """
                SELECT FolderId, ParentFolderId, Name FROM identity_user_folders WHERE OwnerUserId = @Owner AND FolderId = @FolderId
                """;
            folder = await connection.QuerySingleOrDefaultAsync<FolderRow>(
                new CommandDefinition(select, args, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (folder is null)
            {
                return null;
            }
        }

        const string children = """
            SELECT FolderId, ParentFolderId, Name FROM identity_user_folders
            WHERE OwnerUserId = @Owner AND ParentFolderId IS @FolderId ORDER BY Name, FolderId
            """;
        var folders = await connection.QueryAsync<FolderRow>(
            new CommandDefinition(children, args, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        const string references = """
            SELECT EntityKind, EntityKey, AddedAt FROM identity_folder_items
            WHERE OwnerUserId = @Owner AND FolderId = @FolderId ORDER BY AddedAt, EntityKind, EntityKey
            """;
        var items = folderId is null
            ? []
            : await connection.QueryAsync<ItemRow>(
                new CommandDefinition(references, args, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(folder?.ToFolder(), folders.Select(static r => r.ToFolder()).ToArray(), items.Select(static r => r.ToItem()).ToArray());
    }

    private async Task<UserDataStatus> WithWriterAsync(
        Func<SqliteConnection, SqliteTransaction, Task<UserDataStatus>> action,
        CancellationToken cancellationToken)
    {
        var connection = await SqliteUserDataConnection.OpenAsync(connectionProvider, cancellationToken).ConfigureAwait(false);
        await using var disposeConnection = connection.ConfigureAwait(false);

        // SQLite serializes writers across processes before the folder checks run.
        var transaction = connection.BeginTransaction(deferred: false);
        await using var disposeTransaction = transaction.ConfigureAwait(false);
        var operation = action?.Invoke(connection, transaction) ?? throw new ArgumentNullException(nameof(action));
        var result = await operation.ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<int> ExecuteAsync(string sql, object args, CancellationToken cancellationToken)
    {
        var connection = await SqliteUserDataConnection.OpenAsync(connectionProvider, cancellationToken).ConfigureAwait(false);
        await using var disposeConnection = connection.ConfigureAwait(false);
        return await connection.ExecuteAsync(new CommandDefinition(sql, args, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private sealed record FolderRow(string FolderId, string? ParentFolderId, string Name)
    {
        internal UserFolder ToFolder()
            => new(Guid.Parse(FolderId), ParentFolderId is null ? null : Guid.Parse(ParentFolderId), Name);
    }

    private sealed record ItemRow(string EntityKind, string EntityKey, long AddedAt)
    {
        internal FolderItem ToItem() => new(new(EntityKind, EntityKey), DateTimeOffset.FromUnixTimeMilliseconds(AddedAt));
    }
}
