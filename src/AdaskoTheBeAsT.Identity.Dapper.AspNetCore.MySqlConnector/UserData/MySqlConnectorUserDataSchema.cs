using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using MySqlConnectorConnection = global::MySqlConnector.MySqlConnection;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySqlConnector.UserData;

public static class MySqlConnectorUserDataSchema
{
    private static readonly SqlDialect MySqlConnectorDialect = new(SqlEngine.MySql);

    public static IReadOnlyList<string> BuildProfilesStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildProfilesStatements(MySqlConnectorDialect, keyType, options);

    public static IReadOnlyList<string> BuildFoldersStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildFoldersStatements(MySqlConnectorDialect, keyType, options);

    public static Task ApplyProfilesAsync<TKey>(
        MySqlConnectorConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        RelationalUserDataSchema.ApplyProfilesAsync<TKey>(connection, MySqlConnectorDialect, options, cancellationToken: cancellationToken);

    public static Task ApplyProfilesAsync(
        MySqlConnectorConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyProfilesAsync(connection, MySqlConnectorDialect, keyType, options, cancellationToken: cancellationToken);

    public static Task ApplyFoldersAsync<TKey>(
        MySqlConnectorConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        RelationalUserDataSchema.ApplyFoldersAsync<TKey>(connection, MySqlConnectorDialect, options, cancellationToken: cancellationToken);

    public static Task ApplyFoldersAsync(
        MySqlConnectorConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyFoldersAsync(connection, MySqlConnectorDialect, keyType, options, cancellationToken: cancellationToken);

    internal static SqlDialect GetDialect() => MySqlConnectorDialect;
}
