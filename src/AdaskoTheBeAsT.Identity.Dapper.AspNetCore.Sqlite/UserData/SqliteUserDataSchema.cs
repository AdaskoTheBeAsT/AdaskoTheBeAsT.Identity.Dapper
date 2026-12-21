using System.Data.Common;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Microsoft.Data.Sqlite;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.UserData;

public static class SqliteUserDataSchema
{
    private static readonly SqlDialect SqliteDialect = new(SqlEngine.Sqlite);

    public static IReadOnlyList<string> BuildProfilesStatements(UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildProfilesStatements(SqliteDialect, UserDataKeyType.Guid, options);

    public static IReadOnlyList<string> BuildFoldersStatements(UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildFoldersStatements(SqliteDialect, UserDataKeyType.Guid, options);

    public static Task ApplyProfilesAsync(SqliteConnection connection, CancellationToken cancellationToken = default) =>
        ApplyProfilesAsync(connection, options: null, cancellationToken);

    public static Task ApplyProfilesAsync(
        SqliteConnection connection,
        UserDataStoreOptions? options,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyProfilesAsync(
            connection,
            SqliteDialect,
            UserDataKeyType.Guid,
            options,
            BeginWriteTransactionAsync,
            cancellationToken);

    public static Task ApplyFoldersAsync(SqliteConnection connection, CancellationToken cancellationToken = default) =>
        ApplyFoldersAsync(connection, options: null, cancellationToken);

    public static Task ApplyFoldersAsync(
        SqliteConnection connection,
        UserDataStoreOptions? options,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyFoldersAsync(
            connection,
            SqliteDialect,
            UserDataKeyType.Guid,
            options,
            BeginWriteTransactionAsync,
            cancellationToken);

    internal static SqlDialect GetDialect() => SqliteDialect;

    internal static async Task EnableForeignKeysAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = "PRAGMA foreign_keys = ON";
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal static Task<DbTransaction> BeginTransactionAsync(
        DbConnection connection,
        bool isWrite,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<DbTransaction>(((SqliteConnection)connection).BeginTransaction(deferred: !isWrite));
    }

    private static Task<DbTransaction> BeginWriteTransactionAsync(
        DbConnection connection,
        CancellationToken cancellationToken) =>
        BeginTransactionAsync(connection, isWrite: true, cancellationToken);
}
