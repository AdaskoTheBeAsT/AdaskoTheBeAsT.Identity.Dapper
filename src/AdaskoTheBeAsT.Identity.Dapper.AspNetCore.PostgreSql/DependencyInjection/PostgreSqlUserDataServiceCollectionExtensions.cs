using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.PostgreSql.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.PostgreSql.DependencyInjection;

public static class PostgreSqlUserDataServiceCollectionExtensions
{
    public static IServiceCollection AddPostgreSqlUserProfiles<TKey, TProfile>(
        this IServiceCollection services,
        Func<TProfile, bool> validate,
        int schemaVersion = 1,
        Func<int, JsonElement, TProfile>? readOlderProfile = null,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull
        where TProfile : class =>
        RelationalUserDataRegistration.AddProfiles<NpgsqlConnection, TKey, TProfile>(
            services,
            PostgreSqlUserDataSchema.GetDialect(),
            validate,
            schemaVersion,
            readOlderProfile,
            configure);

    public static IServiceCollection AddPostgreSqlUserFolders<TKey>(
        this IServiceCollection services,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull =>
        RelationalUserDataRegistration.AddFolders<NpgsqlConnection, TKey>(
            services,
            PostgreSqlUserDataSchema.GetDialect(),
            configure);
}
