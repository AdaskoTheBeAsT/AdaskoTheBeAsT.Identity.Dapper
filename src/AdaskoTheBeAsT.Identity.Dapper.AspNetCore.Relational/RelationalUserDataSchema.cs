using System.Data;
using System.Data.Common;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;

internal static class RelationalUserDataSchema
{
    private const string IfNotExistsClause = " IF NOT EXISTS";

    public static IReadOnlyList<string> BuildProfilesStatements(
        SqlDialect dialect,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null)
    {
        var config = RelationalUserDataConfig.Create(dialect, options);
        var userIdType = config.ResolveUserIdColumnType(keyType);
        var statement = BuildProfilesTableSql(config, userIdType);
        return [dialect.IsOracle ? WrapOracleDdl(statement) : statement];
    }

    public static IReadOnlyList<string> BuildFoldersStatements(
        SqlDialect dialect,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null)
    {
        var config = RelationalUserDataConfig.Create(dialect, options);
        var userIdType = config.ResolveUserIdColumnType(keyType);
        var statements = new List<string>
        {
            BuildFoldersTableSql(config, userIdType),
        };

        if (!dialect.IsMySql)
        {
            statements.Add(BuildFoldersParentIndexSql(config));
        }

        statements.Add(BuildFolderItemsTableSql(config, userIdType));

        if (dialect.IsOracle)
        {
            for (var i = 0; i < statements.Count; i++)
            {
                statements[i] = WrapOracleDdl(statements[i]);
            }
        }

        return statements;
    }

    public static Task ApplyProfilesAsync<TKey>(
        DbConnection connection,
        SqlDialect dialect,
        UserDataStoreOptions? options = null,
        Func<DbConnection, CancellationToken, Task<DbTransaction>>? beginTransaction = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        ApplyProfilesAsync(connection, dialect, UserDataStoreHelper.ResolveKeyType<TKey>(), options, beginTransaction, cancellationToken);

    public static Task ApplyProfilesAsync(
        DbConnection connection,
        SqlDialect dialect,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        Func<DbConnection, CancellationToken, Task<DbTransaction>>? beginTransaction = null,
        CancellationToken cancellationToken = default) =>
        ApplyAsync(connection, dialect, BuildProfilesStatements(dialect, keyType, options), beginTransaction, cancellationToken);

    public static Task ApplyFoldersAsync<TKey>(
        DbConnection connection,
        SqlDialect dialect,
        UserDataStoreOptions? options = null,
        Func<DbConnection, CancellationToken, Task<DbTransaction>>? beginTransaction = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        ApplyFoldersAsync(connection, dialect, UserDataStoreHelper.ResolveKeyType<TKey>(), options, beginTransaction, cancellationToken);

    public static Task ApplyFoldersAsync(
        DbConnection connection,
        SqlDialect dialect,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        Func<DbConnection, CancellationToken, Task<DbTransaction>>? beginTransaction = null,
        CancellationToken cancellationToken = default) =>
        ApplyAsync(connection, dialect, BuildFoldersStatements(dialect, keyType, options), beginTransaction, cancellationToken);

    public static async Task ApplyAsync(
        DbConnection connection,
        SqlDialect dialect,
        IReadOnlyList<string> statements,
        Func<DbConnection, CancellationToken, Task<DbTransaction>>? beginTransaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(statements);
        cancellationToken.ThrowIfCancellationRequested();

        if (connection.State != ConnectionState.Open)
        {
            throw new InvalidOperationException("The database connection must be open before applying user data schema statements.");
        }

        if (beginTransaction is not null)
        {
            var transaction = await beginTransaction(connection, cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var session = new RelationalSession(connection, transaction, dialect, cancellationToken);
                foreach (var statement in statements)
                {
                    await session.ExecuteAsync(statement).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        var directSession = new RelationalSession(connection, transaction: null, dialect, cancellationToken);
        foreach (var statement in statements)
        {
            await directSession.ExecuteAsync(statement).ConfigureAwait(false);
        }
    }

    private static string BuildProfilesTableSql(RelationalUserDataConfig config, string? userIdType)
    {
        var dialect = config.Dialect;
        if (dialect.IsSqlite)
        {
            var sqliteKeyType = userIdType is null ? string.Empty : userIdType + " ";
            return $"""
                CREATE TABLE IF NOT EXISTS {config.ProfilesTable} (
                    UserId        {sqliteKeyType}NOT NULL PRIMARY KEY REFERENCES {config.UsersTable}(Id) ON DELETE CASCADE,
                    ProfileJson   TEXT NOT NULL CHECK (json_valid(ProfileJson)),
                    SchemaVersion INTEGER NOT NULL CHECK (SchemaVersion > 0),
                    Revision      TEXT NOT NULL,
                    UpdatedAt     INTEGER NOT NULL
                )
                """;
        }

        if (dialect.IsMySql)
        {
            var fkUser = dialect.Quote($"fk_{config.ProfilesTableName}_user");
            return $"""
                CREATE TABLE IF NOT EXISTS {config.ProfilesTable} (
                    UserId        {userIdType} NOT NULL PRIMARY KEY,
                    ProfileJson   JSON NOT NULL,
                    SchemaVersion INTEGER NOT NULL CHECK (SchemaVersion > 0),
                    Revision      CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
                    UpdatedAt     BIGINT NOT NULL,
                    CONSTRAINT {fkUser} FOREIGN KEY (UserId) REFERENCES {config.UsersTable} (Id) ON DELETE CASCADE
                ) ENGINE=InnoDB
                """;
        }

        var conditional = dialect.IsOracle ? string.Empty : IfNotExistsClause;
        var jsonType = dialect.IsOracle ? "JSON" : "JSONB";
        var revisionType = dialect.IsOracle ? "VARCHAR2(36)" : "VARCHAR(36)";
        var updatedAtType = dialect.IsOracle ? "NUMBER(19)" : "BIGINT";
        return $"""
            CREATE TABLE{conditional} {config.ProfilesTable} (
                UserId        {userIdType} NOT NULL PRIMARY KEY REFERENCES {config.UsersTable} (Id) ON DELETE CASCADE,
                ProfileJson   {jsonType} NOT NULL,
                SchemaVersion INTEGER NOT NULL CHECK (SchemaVersion > 0),
                Revision      {revisionType} NOT NULL,
                UpdatedAt     {updatedAtType} NOT NULL
            )
            """;
    }

    private static string BuildFoldersTableSql(RelationalUserDataConfig config, string? userIdType)
    {
        var dialect = config.Dialect;
        if (dialect.IsSqlite)
        {
            var sqliteKeyType = userIdType is null ? string.Empty : userIdType + " ";
            return $"""
                CREATE TABLE IF NOT EXISTS {config.FoldersTable} (
                    OwnerUserId    {sqliteKeyType}NOT NULL REFERENCES {config.UsersTable}(Id) ON DELETE CASCADE,
                    FolderId       TEXT NOT NULL,
                    ParentFolderId TEXT NULL,
                    Name           TEXT NOT NULL,
                    PRIMARY KEY (OwnerUserId, FolderId),
                    FOREIGN KEY (OwnerUserId, ParentFolderId) REFERENCES {config.FoldersTable}(OwnerUserId, FolderId),
                    CHECK (ParentFolderId IS NULL OR ParentFolderId <> FolderId)
                )
                """;
        }

        if (dialect.IsMySql)
        {
            var fkUser = dialect.Quote($"fk_{config.FoldersTableName}_user");
            var fkParent = dialect.Quote($"fk_{config.FoldersTableName}_parent");
            var ixParent = dialect.Quote($"ix_{config.FoldersTableName}_parent");
            return $"""
                CREATE TABLE IF NOT EXISTS {config.FoldersTable} (
                    OwnerUserId    {userIdType} NOT NULL,
                    FolderId       CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
                    ParentFolderId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NULL,
                    Name           VARCHAR(200) CHARACTER SET utf8mb4 NOT NULL,
                    PRIMARY KEY (OwnerUserId, FolderId),
                    INDEX {ixParent} (OwnerUserId, ParentFolderId),
                    CONSTRAINT {fkUser} FOREIGN KEY (OwnerUserId) REFERENCES {config.UsersTable} (Id) ON DELETE CASCADE,
                    CONSTRAINT {fkParent} FOREIGN KEY (OwnerUserId, ParentFolderId) REFERENCES {config.FoldersTable} (OwnerUserId, FolderId) ON DELETE CASCADE
                ) ENGINE=InnoDB
                """;
        }

        var conditional = dialect.IsOracle ? string.Empty : IfNotExistsClause;
        var idType = dialect.IsOracle ? "VARCHAR2(36)" : "VARCHAR(36)";
        var nameType = dialect.IsOracle ? "VARCHAR2(200 CHAR)" : "VARCHAR(200)";
        var selfFkModifier = dialect.IsOracle ? " DEFERRABLE INITIALLY DEFERRED" : string.Empty;
        return $"""
            CREATE TABLE{conditional} {config.FoldersTable} (
                OwnerUserId    {userIdType} NOT NULL REFERENCES {config.UsersTable} (Id) ON DELETE CASCADE,
                FolderId       {idType} NOT NULL,
                ParentFolderId {idType} NULL,
                Name           {nameType} NOT NULL,
                PRIMARY KEY (OwnerUserId, FolderId),
                FOREIGN KEY (OwnerUserId, ParentFolderId) REFERENCES {config.FoldersTable} (OwnerUserId, FolderId){selfFkModifier},
                CHECK (ParentFolderId IS NULL OR ParentFolderId <> FolderId)
            )
            """;
    }

    private static string BuildFoldersParentIndexSql(RelationalUserDataConfig config)
    {
        var dialect = config.Dialect;
        var indexRaw = dialect.IsOracle
            ? $"IX_{config.FoldersTableName}_PARENT"
            : $"ix_{config.FoldersTableName}_parent";
        if (dialect.IsSqlite && string.IsNullOrEmpty(config.SchemaName))
        {
            return $"""
                CREATE INDEX IF NOT EXISTS {indexRaw}
                    ON {config.FoldersTable}(OwnerUserId, ParentFolderId)
                """;
        }

        var conditional = dialect.IsOracle ? string.Empty : IfNotExistsClause;
        var indexName = dialect.IsSqlite || dialect.IsOracle
            ? dialect.Table(config.SchemaName, indexRaw)
            : dialect.Quote(indexRaw);
        var table = dialect.IsSqlite
            ? dialect.Quote(config.FoldersTableName)
            : config.FoldersTable;
        return $"CREATE INDEX{conditional} {indexName} ON {table} (OwnerUserId, ParentFolderId)";
    }

    private static string BuildFolderItemsTableSql(RelationalUserDataConfig config, string? userIdType)
    {
        var dialect = config.Dialect;
        if (dialect.IsSqlite)
        {
            var sqliteKeyType = userIdType is null ? string.Empty : userIdType + " ";
            return $"""
                CREATE TABLE IF NOT EXISTS {config.FolderItemsTable} (
                    OwnerUserId {sqliteKeyType}NOT NULL,
                    FolderId    TEXT NOT NULL,
                    EntityKind  TEXT NOT NULL,
                    EntityKey   TEXT NOT NULL,
                    AddedAt     INTEGER NOT NULL,
                    PRIMARY KEY (OwnerUserId, FolderId, EntityKind, EntityKey),
                    FOREIGN KEY (OwnerUserId, FolderId) REFERENCES {config.FoldersTable}(OwnerUserId, FolderId) ON DELETE CASCADE
                )
                """;
        }

        if (dialect.IsMySql)
        {
            var fkFolder = dialect.Quote($"fk_{config.FolderItemsTableName}_folder");
            return $"""
                CREATE TABLE IF NOT EXISTS {config.FolderItemsTable} (
                    OwnerUserId {userIdType} NOT NULL,
                    FolderId    CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
                    EntityKind  VARCHAR(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
                    EntityKey   VARCHAR(256) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
                    AddedAt     BIGINT NOT NULL,
                    PRIMARY KEY (OwnerUserId, FolderId, EntityKind, EntityKey),
                    CONSTRAINT {fkFolder} FOREIGN KEY (OwnerUserId, FolderId) REFERENCES {config.FoldersTable} (OwnerUserId, FolderId) ON DELETE CASCADE
                ) ENGINE=InnoDB
                """;
        }

        var conditional = dialect.IsOracle ? string.Empty : IfNotExistsClause;
        var idType = dialect.IsOracle ? "VARCHAR2(36)" : "VARCHAR(36)";
        var kindType = dialect.IsOracle ? "VARCHAR2(64 CHAR)" : "VARCHAR(64)";
        var keyType = dialect.IsOracle ? "VARCHAR2(256 CHAR)" : "VARCHAR(256)";
        var addedAtType = dialect.IsOracle ? "NUMBER(19)" : "BIGINT";
        return $"""
            CREATE TABLE{conditional} {config.FolderItemsTable} (
                OwnerUserId {userIdType} NOT NULL,
                FolderId    {idType} NOT NULL,
                EntityKind  {kindType} NOT NULL,
                EntityKey   {keyType} NOT NULL,
                AddedAt     {addedAtType} NOT NULL,
                PRIMARY KEY (OwnerUserId, FolderId, EntityKind, EntityKey),
                FOREIGN KEY (OwnerUserId, FolderId) REFERENCES {config.FoldersTable} (OwnerUserId, FolderId) ON DELETE CASCADE
            )
            """;
    }

    private static string WrapOracleDdl(string statement)
    {
        var ddl = string.Join(
            ' ',
            statement.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return $"BEGIN EXECUTE IMMEDIATE '{ddl}'; EXCEPTION WHEN OTHERS THEN IF SQLCODE <> -955 THEN RAISE; END IF; END;";
    }
}
