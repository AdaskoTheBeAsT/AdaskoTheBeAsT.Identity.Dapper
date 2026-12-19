using System.Globalization;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;

internal sealed class RelationalUserFolderStore<TKey>(
    RelationalUserDataDatabase database,
    IEnumerable<IFolderEntityResolver<TKey>> resolvers) : UserFolderStoreBase<TKey>(resolvers)
    where TKey : notnull
{
    public override Task<UserDataStatus> MoveAsync(
        TKey ownerId,
        Guid folderId,
        Guid? parentFolderId,
        CancellationToken cancellationToken = default)
    {
        var owner = database.Config.ConvertUserKey(ownerId);
        return database.WriteOwnerAsync(
            owner,
            async (session, ownerExists) =>
            {
                if (!ownerExists
                    || !await FolderExistsAsync(session, owner, folderId).ConfigureAwait(false)
                    || (parentFolderId is Guid parent
                        && !await FolderExistsAsync(session, owner, parent).ConfigureAwait(false)))
                {
                    return UserDataStatus.NotFound;
                }

                if (parentFolderId is Guid targetParent
                    && (targetParent == folderId
                        || await WouldCreateCycleAsync(session, owner, folderId, targetParent).ConfigureAwait(false)))
                {
                    return UserDataStatus.Conflict;
                }

                var updateSql = $"""
                    UPDATE {database.Config.FoldersTable} SET ParentFolderId = @p2
                    WHERE OwnerUserId = @p0 AND FolderId = @p1
                    """;
                await session.ExecuteAsync(updateSql, owner, FormatId(folderId), FormatId(parentFolderId)).ConfigureAwait(false);
                return UserDataStatus.Success;
            },
            cancellationToken);
    }

    public override Task<UserDataStatus> DeleteAsync(TKey ownerId, Guid folderId, CancellationToken cancellationToken = default)
    {
        var owner = database.Config.ConvertUserKey(ownerId);
        return database.WriteOwnerAsync(
            owner,
            async (session, ownerExists) =>
            {
                if (!ownerExists || !await FolderExistsAsync(session, owner, folderId).ConfigureAwait(false))
                {
                    return UserDataStatus.NotFound;
                }

                var idText = FormatId(folderId);
                var hasChildren = await RowExistsAsync(
                    session,
                    $"SELECT 1 FROM {database.Config.FoldersTable} WHERE OwnerUserId = @p0 AND ParentFolderId = @p1",
                    owner,
                    idText).ConfigureAwait(false);
                if (hasChildren)
                {
                    return UserDataStatus.Conflict;
                }

                var hasItems = await RowExistsAsync(
                    session,
                    $"SELECT 1 FROM {database.Config.FolderItemsTable} WHERE OwnerUserId = @p0 AND FolderId = @p1",
                    owner,
                    idText).ConfigureAwait(false);
                if (hasItems)
                {
                    return UserDataStatus.Conflict;
                }

                var deleteSql = $"DELETE FROM {database.Config.FoldersTable} WHERE OwnerUserId = @p0 AND FolderId = @p1";
                var removed = await session.ExecuteAsync(deleteSql, owner, idText).ConfigureAwait(false);
                return removed == 0 ? UserDataStatus.NotFound : UserDataStatus.Success;
            },
            cancellationToken);
    }

    protected override Task<FolderCreationResult> CreateFolderAsync(
        TKey ownerId,
        Guid? parentFolderId,
        Guid folderId,
        string trimmedName,
        CancellationToken cancellationToken)
    {
        var owner = database.Config.ConvertUserKey(ownerId);
        return database.WriteOwnerAsync(
            owner,
            async (session, ownerExists) =>
            {
                if (!ownerExists)
                {
                    return new FolderCreationResult(UserDataStatus.NotFound);
                }

                if (parentFolderId is Guid parent
                    && !await FolderExistsAsync(session, owner, parent).ConfigureAwait(false))
                {
                    return new FolderCreationResult(UserDataStatus.NotFound);
                }

                var sql = $"""
                    INSERT INTO {database.Config.FoldersTable} (OwnerUserId, FolderId, ParentFolderId, Name)
                    SELECT u.Id, @p1, @p2, @p3 FROM {database.Config.UsersTable} u WHERE u.Id = @p0
                    """;
                var written = await session.ExecuteAsync(
                    sql,
                    owner,
                    FormatId(folderId),
                    FormatId(parentFolderId),
                    trimmedName).ConfigureAwait(false);
                return written == 0
                    ? new FolderCreationResult(UserDataStatus.NotFound)
                    : new FolderCreationResult(UserDataStatus.Success, folderId);
            },
            cancellationToken);
    }

    protected override async Task<UserDataStatus> RenameFolderAsync(
        TKey ownerId,
        Guid folderId,
        string trimmedName,
        CancellationToken cancellationToken)
    {
        var sql = $"UPDATE {database.Config.FoldersTable} SET Name = @p2 WHERE OwnerUserId = @p0 AND FolderId = @p1";
        var written = await database.ExecuteAsync(
            sql,
            cancellationToken,
            database.Config.ConvertUserKey(ownerId),
            FormatId(folderId),
            trimmedName).ConfigureAwait(false);
        return written == 0 ? UserDataStatus.NotFound : UserDataStatus.Success;
    }

    protected override Task<UserDataStatus> LinkEntityAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference entity,
        long addedAtUnixMs,
        CancellationToken cancellationToken)
    {
        var owner = database.Config.ConvertUserKey(ownerId);
        return database.WriteOwnerAsync(
            owner,
            async (session, ownerExists) =>
            {
                if (!ownerExists || !await FolderExistsAsync(session, owner, folderId).ConfigureAwait(false))
                {
                    return UserDataStatus.NotFound;
                }

                var idText = FormatId(folderId);
                var sql = BuildInsertItemSql();
                var written = await session.ExecuteAsync(
                    sql,
                    owner,
                    idText,
                    entity.EntityKind,
                    entity.EntityKey,
                    addedAtUnixMs).ConfigureAwait(false);
                return written == 0 ? UserDataStatus.Conflict : UserDataStatus.Success;
            },
            cancellationToken);
    }

    protected override Task<UserDataStatus> RemoveItemsAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference? entity,
        CancellationToken cancellationToken)
    {
        var owner = database.Config.ConvertUserKey(ownerId);
        return database.WriteOwnerAsync(
            owner,
            async (session, ownerExists) =>
            {
                if (!ownerExists || !await FolderExistsAsync(session, owner, folderId).ConfigureAwait(false))
                {
                    return UserDataStatus.NotFound;
                }

                if (entity is null)
                {
                    var clearSql = $"DELETE FROM {database.Config.FolderItemsTable} WHERE OwnerUserId = @p0 AND FolderId = @p1";
                    await session.ExecuteAsync(clearSql, owner, FormatId(folderId)).ConfigureAwait(false);
                }
                else
                {
                    var unlinkSql = $"""
                        DELETE FROM {database.Config.FolderItemsTable}
                        WHERE OwnerUserId = @p0 AND FolderId = @p1 AND EntityKind = @p2 AND EntityKey = @p3
                        """;
                    await session.ExecuteAsync(unlinkSql, owner, FormatId(folderId), entity.EntityKind, entity.EntityKey).ConfigureAwait(false);
                }

                return UserDataStatus.Success;
            },
            cancellationToken);
    }

    protected override Task<FolderContents?> ReadContentsAsync(TKey ownerId, Guid? folderId, CancellationToken cancellationToken)
    {
        var owner = database.Config.ConvertUserKey(ownerId);
        return database.ReadTransactionAsync<FolderContents?>(
            async session =>
            {
                FolderRow? folder = null;
                if (folderId is Guid currentFolderId)
                {
                    var selectSql = $"""
                        SELECT FolderId, ParentFolderId, Name FROM {database.Config.FoldersTable}
                        WHERE OwnerUserId = @p0 AND FolderId = @p1
                        """;
                    var found = await session.QueryAsync(selectSql, ReadFolderRow, owner, FormatId(currentFolderId)).ConfigureAwait(false);
                    if (found.Count == 0)
                    {
                        return null;
                    }

                    folder = found[0];
                }

                List<FolderRow> folders;
                if (folderId is Guid parentId)
                {
                    var childrenSql = $"""
                        SELECT FolderId, ParentFolderId, Name FROM {database.Config.FoldersTable}
                        WHERE OwnerUserId = @p0 AND ParentFolderId = @p1
                        ORDER BY Name, FolderId
                        """;
                    folders = await session.QueryAsync(childrenSql, ReadFolderRow, owner, FormatId(parentId)).ConfigureAwait(false);
                }
                else
                {
                    var rootChildrenSql = $"""
                        SELECT FolderId, ParentFolderId, Name FROM {database.Config.FoldersTable}
                        WHERE OwnerUserId = @p0 AND ParentFolderId IS NULL
                        ORDER BY Name, FolderId
                        """;
                    folders = await session.QueryAsync(rootChildrenSql, ReadFolderRow, owner).ConfigureAwait(false);
                }

                IReadOnlyList<FolderItem> items;
                if (folderId is Guid itemFolderId)
                {
                    var itemsSql = $"""
                        SELECT EntityKind, EntityKey, AddedAt FROM {database.Config.FolderItemsTable}
                        WHERE OwnerUserId = @p0 AND FolderId = @p1
                        ORDER BY AddedAt, EntityKind, EntityKey
                        """;
                    var itemRows = await session.QueryAsync(itemsSql, ReadItemRow, owner, FormatId(itemFolderId)).ConfigureAwait(false);
                    items = itemRows.Select(static r => r.ToItem()).ToArray();
                }
                else
                {
                    items = [];
                }

                return new FolderContents(folder?.ToFolder(), folders.Select(static r => r.ToFolder()).ToArray(), items);
            },
            cancellationToken);
    }

    private static string? FormatId(Guid? folderId) => folderId?.ToString("D");

    private static string FormatId(Guid folderId) => folderId.ToString("D");

    private static Guid ReadGuid(System.Data.Common.DbDataReader reader, int ordinal) =>
        reader.GetValue(ordinal) switch
        {
            Guid guid => guid,
            string text => Guid.Parse(text),
            var value => Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
        };

    private static FolderRow ReadFolderRow(System.Data.Common.DbDataReader reader) =>
        new(ReadGuid(reader, 0), reader.IsDBNull(1) ? null : ReadGuid(reader, 1), reader.GetString(2));

    private static ItemRow ReadItemRow(System.Data.Common.DbDataReader reader) =>
        new(reader.GetString(0), reader.GetString(1), Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture));

    private string LimitOne(string sql) =>
        database.Dialect.IsOracle ? sql + " FETCH FIRST 1 ROWS ONLY" : sql + " LIMIT 1";

    private async Task<bool> RowExistsAsync(RelationalSession session, string sql, params object?[] args)
    {
        var rows = await session.QueryAsync(LimitOne(sql), static _ => 1, args).ConfigureAwait(false);
        return rows.Count > 0;
    }

    private Task<bool> FolderExistsAsync(RelationalSession session, object owner, Guid folderId) =>
        RowExistsAsync(
            session,
            $"SELECT 1 FROM {database.Config.FoldersTable} WHERE OwnerUserId = @p0 AND FolderId = @p1",
            owner,
            FormatId(folderId));

    private Task<bool> WouldCreateCycleAsync(RelationalSession session, object owner, Guid folderId, Guid targetParentId)
    {
        string sql;
        if (database.Dialect.IsOracle)
        {
            sql = $"""
                WITH ancestors (FolderId) AS (
                    SELECT ParentFolderId
                    FROM {database.Config.FoldersTable}
                    WHERE OwnerUserId = @p0 AND FolderId = @p1 AND ParentFolderId IS NOT NULL
                    UNION ALL
                    SELECT f.ParentFolderId
                    FROM {database.Config.FoldersTable} f
                    INNER JOIN ancestors a ON a.FolderId = f.FolderId
                    WHERE f.OwnerUserId = @p0 AND f.ParentFolderId IS NOT NULL
                )
                CYCLE FolderId SET is_cycle TO '1' DEFAULT '0'
                SELECT 1 FROM ancestors WHERE FolderId = @p2
                """;
        }
        else
        {
            sql = $"""
                WITH RECURSIVE ancestors (FolderId) AS (
                    SELECT ParentFolderId
                    FROM {database.Config.FoldersTable}
                    WHERE OwnerUserId = @p0 AND FolderId = @p1 AND ParentFolderId IS NOT NULL
                    UNION
                    SELECT f.ParentFolderId
                    FROM {database.Config.FoldersTable} f
                    INNER JOIN ancestors a ON a.FolderId = f.FolderId
                    WHERE f.OwnerUserId = @p0 AND f.ParentFolderId IS NOT NULL
                )
                SELECT 1 FROM ancestors WHERE FolderId = @p2
                """;
        }

        return RowExistsAsync(session, sql, owner, FormatId(targetParentId), FormatId(folderId));
    }

    private string BuildInsertItemSql()
    {
        if (database.Dialect.IsOracle)
        {
            return $"""
                INSERT INTO {database.Config.FolderItemsTable} (OwnerUserId, FolderId, EntityKind, EntityKey, AddedAt)
                SELECT u.Id, @p1, @p2, @p3, @p4 FROM {database.Config.UsersTable} u
                WHERE u.Id = @p0
                  AND NOT EXISTS (
                      SELECT 1 FROM {database.Config.FolderItemsTable}
                      WHERE OwnerUserId = u.Id AND FolderId = @p1 AND EntityKind = @p2 AND EntityKey = @p3)
                """;
        }

        if (database.Dialect.IsMySql)
        {
            return $"""
                INSERT IGNORE INTO {database.Config.FolderItemsTable} (OwnerUserId, FolderId, EntityKind, EntityKey, AddedAt)
                SELECT u.Id, @p1, @p2, @p3, @p4 FROM {database.Config.UsersTable} u WHERE u.Id = @p0
                """;
        }

        return $"""
            INSERT INTO {database.Config.FolderItemsTable} (OwnerUserId, FolderId, EntityKind, EntityKey, AddedAt)
            SELECT u.Id, @p1, @p2, @p3, @p4 FROM {database.Config.UsersTable} u WHERE u.Id = @p0
            ON CONFLICT (OwnerUserId, FolderId, EntityKind, EntityKey) DO NOTHING
            """;
    }

    private sealed record FolderRow(Guid FolderId, Guid? ParentFolderId, string Name)
    {
        internal UserFolder ToFolder() => new(FolderId, ParentFolderId, Name);
    }

    private sealed record ItemRow(string EntityKind, string EntityKey, long AddedAt)
    {
        internal FolderItem ToItem() => new(new(EntityKind, EntityKey), DateTimeOffset.FromUnixTimeMilliseconds(AddedAt));
    }
}
