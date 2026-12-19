using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Internal;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.UserData;

public static class SqlServerUserDataSchema
{
    public static IReadOnlyList<string> BuildProfilesStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null)
    {
        var config = SqlServerUserDataConfig.Create(options);
        var userIdType = config.ResolveUserIdColumnType(keyType);
        var statements = new List<string>();
        AddSchemaStatementIfNeeded(config, statements);
        statements.Add(BuildProfilesTableSql(config, userIdType));
        return statements;
    }

    public static IReadOnlyList<string> BuildFoldersStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null)
    {
        var config = SqlServerUserDataConfig.Create(options);
        var userIdType = config.ResolveUserIdColumnType(keyType);
        var statements = new List<string>();
        AddSchemaStatementIfNeeded(config, statements);
        statements.Add(BuildFoldersTableSql(config, userIdType));
        statements.Add(BuildFolderItemsTableSql(config, userIdType));
        return statements;
    }

    public static string BuildCreateProfilesSql(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        string.Join(Environment.NewLine + Environment.NewLine, BuildProfilesStatements(keyType, options));

    public static string BuildCreateFoldersSql(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        string.Join(Environment.NewLine + Environment.NewLine, BuildFoldersStatements(keyType, options));

    public static Task ApplyProfilesAsync<TKey>(
        SqlConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        ApplyProfilesAsync(connection, SqlServerUserDataConfig.ResolveKeyType<TKey>(), options, cancellationToken);

    public static Task ApplyProfilesAsync(
        SqlConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ApplyStatementsAsync(connection, BuildProfilesStatements(keyType, options), cancellationToken);

    public static Task ApplyFoldersAsync<TKey>(
        SqlConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        ApplyFoldersAsync(connection, SqlServerUserDataConfig.ResolveKeyType<TKey>(), options, cancellationToken);

    public static Task ApplyFoldersAsync(
        SqlConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ApplyStatementsAsync(connection, BuildFoldersStatements(keyType, options), cancellationToken);

    private static void AddSchemaStatementIfNeeded(SqlServerUserDataConfig config, List<string> statements)
    {
        if (!string.Equals(config.SchemaName, "dbo", StringComparison.OrdinalIgnoreCase))
        {
            var quotedSchema = SqlIdentifierValidator.QuoteIdentifier(config.SchemaName, nameof(config.SchemaName));
            statements.Add(
                $"""
                IF SCHEMA_ID(N'{config.SchemaName}') IS NULL
                    EXEC(N'CREATE SCHEMA {quotedSchema}');
                """);
        }
    }

    private static string BuildProfilesTableSql(SqlServerUserDataConfig config, string userIdType) =>
        $"""
        IF OBJECT_ID(N'[{config.SchemaName}].[{config.ProfilesTableName}]', N'U') IS NULL
        BEGIN
            CREATE TABLE {config.ProfilesTable} (
                [UserId]        {userIdType} NOT NULL
                    CONSTRAINT [PK_{config.ProfilesTableName}] PRIMARY KEY CLUSTERED
                    CONSTRAINT [FK_{config.ProfilesTableName}_{config.IdentityUsersTableName}] FOREIGN KEY REFERENCES {config.UsersTable}([Id]) ON DELETE CASCADE,
                [ProfileJson]   JSON NOT NULL,
                [SchemaVersion] INT NOT NULL
                    CONSTRAINT [CK_{config.ProfilesTableName}_SchemaVersion] CHECK ([SchemaVersion] > 0),
                [Revision]      UNIQUEIDENTIFIER NOT NULL,
                [UpdatedAt]     BIGINT NOT NULL
            );
        END;
        """;

    private static string BuildFoldersTableSql(SqlServerUserDataConfig config, string userIdType) =>
        $"""
        IF OBJECT_ID(N'[{config.SchemaName}].[{config.FoldersTableName}]', N'U') IS NULL
        BEGIN
            CREATE TABLE {config.FoldersTable} (
                [OwnerUserId]    {userIdType} NOT NULL
                    CONSTRAINT [FK_{config.FoldersTableName}_{config.IdentityUsersTableName}] FOREIGN KEY REFERENCES {config.UsersTable}([Id]) ON DELETE CASCADE,
                [FolderId]       UNIQUEIDENTIFIER NOT NULL,
                [ParentFolderId] UNIQUEIDENTIFIER NULL,
                [Name]           NVARCHAR(200) NOT NULL,
                CONSTRAINT [PK_{config.FoldersTableName}] PRIMARY KEY NONCLUSTERED ([OwnerUserId], [FolderId]),
                CONSTRAINT [FK_{config.FoldersTableName}_Parent] FOREIGN KEY ([OwnerUserId], [ParentFolderId])
                    REFERENCES {config.FoldersTable}([OwnerUserId], [FolderId]),
                CONSTRAINT [CK_{config.FoldersTableName}_NoSelfParent] CHECK ([ParentFolderId] IS NULL OR [ParentFolderId] <> [FolderId])
            );
            CREATE NONCLUSTERED INDEX [IX_{config.FoldersTableName}_Parent]
                ON {config.FoldersTable}([OwnerUserId] ASC, [ParentFolderId] ASC);
        END;
        """;

    private static string BuildFolderItemsTableSql(SqlServerUserDataConfig config, string userIdType) =>
        $"""
        IF OBJECT_ID(N'[{config.SchemaName}].[{config.FolderItemsTableName}]', N'U') IS NULL
        BEGIN
            CREATE TABLE {config.FolderItemsTable} (
                [OwnerUserId] {userIdType} NOT NULL,
                [FolderId]    UNIQUEIDENTIFIER NOT NULL,
                [EntityKind]  NVARCHAR(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                [EntityKey]   NVARCHAR(256) COLLATE Latin1_General_100_BIN2 NOT NULL,
                [AddedAt]     BIGINT NOT NULL,
                CONSTRAINT [PK_{config.FolderItemsTableName}] PRIMARY KEY NONCLUSTERED ([OwnerUserId], [FolderId], [EntityKind], [EntityKey]),
                CONSTRAINT [FK_{config.FolderItemsTableName}_{config.FoldersTableName}] FOREIGN KEY ([OwnerUserId], [FolderId])
                    REFERENCES {config.FoldersTable}([OwnerUserId], [FolderId]) ON DELETE CASCADE
            );
        END;
        """;

    private static async Task ApplyStatementsAsync(
        SqlConnection connection,
        IReadOnlyList<string> statements,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        cancellationToken.ThrowIfCancellationRequested();

        if (connection.State != ConnectionState.Open)
        {
            throw new InvalidOperationException("The database connection must be open before applying user data schema statements.");
        }

        foreach (var statement in statements)
        {
            await connection.ExecuteAsync(new CommandDefinition(statement, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }
    }
}
