using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Npgsql;
using NpgsqlTypes;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.PostgreSql.UserData;

public static class PostgreSqlUserDataSchema
{
    private static readonly SqlDialect Dialect = new(
        SqlEngine.PostgreSql,
        configurePayload: parameter => ((NpgsqlParameter)parameter).NpgsqlDbType = NpgsqlDbType.Jsonb);

    public static IReadOnlyList<string> BuildProfilesStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildProfilesStatements(Dialect, keyType, options);

    public static IReadOnlyList<string> BuildFoldersStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildFoldersStatements(Dialect, keyType, options);

    public static Task ApplyProfilesAsync<TKey>(
        NpgsqlConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        ApplyProfilesAsync(connection, RelationalUserDataConfig.ResolveKeyType<TKey>(), options, cancellationToken);

    public static Task ApplyProfilesAsync(
        NpgsqlConnection connection,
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
        NpgsqlConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        ApplyFoldersAsync(connection, RelationalUserDataConfig.ResolveKeyType<TKey>(), options, cancellationToken);

    public static Task ApplyFoldersAsync(
        NpgsqlConnection connection,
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
