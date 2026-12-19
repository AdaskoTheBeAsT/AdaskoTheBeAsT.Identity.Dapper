using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Oracle.ManagedDataAccess.Client;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Oracle.UserData;

public static class OracleUserDataSchema
{
    private static readonly SqlDialect Dialect = new(
        SqlEngine.Oracle,
        configureCommand: command => ((OracleCommand)command).BindByName = true,
        configurePayload: parameter => ((OracleParameter)parameter).OracleDbType = OracleDbType.Json);

    public static IReadOnlyList<string> BuildProfilesStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildProfilesStatements(Dialect, keyType, options);

    public static IReadOnlyList<string> BuildFoldersStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildFoldersStatements(Dialect, keyType, options);

    public static Task ApplyProfilesAsync<TKey>(
        OracleConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        ApplyProfilesAsync(connection, RelationalUserDataConfig.ResolveKeyType<TKey>(), options, cancellationToken);

    public static Task ApplyProfilesAsync(
        OracleConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyAsync(
            connection,
            Dialect,
            BuildProfilesStatements(keyType, options),
            beginTransaction: null,
            cancellationToken);

    public static Task ApplyFoldersAsync<TKey>(
        OracleConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        ApplyFoldersAsync(connection, RelationalUserDataConfig.ResolveKeyType<TKey>(), options, cancellationToken);

    public static Task ApplyFoldersAsync(
        OracleConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyAsync(
            connection,
            Dialect,
            BuildFoldersStatements(keyType, options),
            beginTransaction: null,
            cancellationToken);

    internal static SqlDialect GetDialect() => Dialect;
}
