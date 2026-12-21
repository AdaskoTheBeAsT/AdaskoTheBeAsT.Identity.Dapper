using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Npgsql;
using NpgsqlTypes;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.PostgreSql.UserData;

public static class PostgreSqlUserDataSchema
{
    private static readonly SqlDialect PostgreSqlDialect = new(
        SqlEngine.PostgreSql,
        configurePayload: parameter => ((NpgsqlParameter)parameter).NpgsqlDbType = NpgsqlDbType.Jsonb);

    public static IReadOnlyList<string> BuildProfilesStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildProfilesStatements(PostgreSqlDialect, keyType, options);

    public static IReadOnlyList<string> BuildFoldersStatements(
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null) =>
        RelationalUserDataSchema.BuildFoldersStatements(PostgreSqlDialect, keyType, options);

    public static Task ApplyProfilesAsync<TKey>(
        NpgsqlConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        RelationalUserDataSchema.ApplyProfilesAsync<TKey>(connection, PostgreSqlDialect, options, cancellationToken: cancellationToken);

    public static Task ApplyProfilesAsync(
        NpgsqlConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyProfilesAsync(connection, PostgreSqlDialect, keyType, options, cancellationToken: cancellationToken);

    public static Task ApplyFoldersAsync<TKey>(
        NpgsqlConnection connection,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default)
        where TKey : notnull =>
        RelationalUserDataSchema.ApplyFoldersAsync<TKey>(connection, PostgreSqlDialect, options, cancellationToken: cancellationToken);

    public static Task ApplyFoldersAsync(
        NpgsqlConnection connection,
        UserDataKeyType keyType = UserDataKeyType.Guid,
        UserDataStoreOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RelationalUserDataSchema.ApplyFoldersAsync(connection, PostgreSqlDialect, keyType, options, cancellationToken: cancellationToken);

    internal static SqlDialect GetDialect() => PostgreSqlDialect;
}
