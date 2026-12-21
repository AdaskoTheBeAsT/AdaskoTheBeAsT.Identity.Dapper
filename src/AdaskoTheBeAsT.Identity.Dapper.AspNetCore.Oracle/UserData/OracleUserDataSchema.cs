using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Oracle.ManagedDataAccess.Client;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Oracle.UserData;

public static class OracleUserDataSchema
{
    private static readonly SqlDialect OracleDialect = new(
        SqlEngine.Oracle,
        configureCommand: command => ((OracleCommand)command).BindByName = true,
        configurePayload: parameter => ((OracleParameter)parameter).OracleDbType = OracleDbType.Json);

    public static IReadOnlyList<string> BuildProfilesStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildProfilesStatements(OracleDialect, keyType, options);

    public static IReadOnlyList<string> BuildFoldersStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildFoldersStatements(OracleDialect, keyType, options);

    public static Task ApplyProfilesAsync<TKey>(
        OracleConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        RelationalUserDataSchema.ApplyProfilesAsync<TKey>(connection, OracleDialect, options, cancellationToken: cancellationToken);

    public static Task ApplyProfilesAsync(
        OracleConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyProfilesAsync(connection, OracleDialect, keyType, options, cancellationToken: cancellationToken);

    public static Task ApplyFoldersAsync<TKey>(
        OracleConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        RelationalUserDataSchema.ApplyFoldersAsync<TKey>(connection, OracleDialect, options, cancellationToken: cancellationToken);

    public static Task ApplyFoldersAsync(
        OracleConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyFoldersAsync(connection, OracleDialect, keyType, options, cancellationToken: cancellationToken);

    internal static SqlDialect GetDialect() => OracleDialect;
}
