using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using MySqlDataConnection = MySql.Data.MySqlClient.MySqlConnection;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySql.UserData;

public static class MySqlUserDataSchema
{
    private static readonly SqlDialect MySqlDialect = new(SqlEngine.MySql);

    public static IReadOnlyList<string> BuildProfilesStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildProfilesStatements(MySqlDialect, keyType, options);

    public static IReadOnlyList<string> BuildFoldersStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildFoldersStatements(MySqlDialect, keyType, options);

    public static Task ApplyProfilesAsync<TKey>(
        MySqlDataConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        RelationalUserDataSchema.ApplyProfilesAsync<TKey>(connection, MySqlDialect, options, cancellationToken: cancellationToken);

    public static Task ApplyProfilesAsync(
        MySqlDataConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyProfilesAsync(connection, MySqlDialect, keyType, options, cancellationToken: cancellationToken);

    public static Task ApplyFoldersAsync<TKey>(
        MySqlDataConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        RelationalUserDataSchema.ApplyFoldersAsync<TKey>(connection, MySqlDialect, options, cancellationToken: cancellationToken);

    public static Task ApplyFoldersAsync(
        MySqlDataConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyFoldersAsync(connection, MySqlDialect, keyType, options, cancellationToken: cancellationToken);

    internal static SqlDialect GetDialect() => MySqlDialect;
}
