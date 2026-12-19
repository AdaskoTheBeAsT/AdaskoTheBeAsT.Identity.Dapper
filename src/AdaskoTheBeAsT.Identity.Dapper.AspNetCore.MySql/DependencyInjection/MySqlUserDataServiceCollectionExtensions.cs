using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySql.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Microsoft.Extensions.DependencyInjection;
using MySqlDataConnection = MySql.Data.MySqlClient.MySqlConnection;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySql.DependencyInjection;

public static class MySqlUserDataServiceCollectionExtensions
{
    public static IServiceCollection AddMySqlUserProfiles<TKey, TProfile>(
        this IServiceCollection services,
        Func<TProfile, bool> validate,
        int schemaVersion = 1,
        Func<int, JsonElement, TProfile>? readOlderProfile = null,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull
        where TProfile : class =>
        RelationalUserDataRegistration.AddProfiles<MySqlDataConnection, TKey, TProfile>(
            services,
            MySqlUserDataSchema.GetDialect(),
            validate,
            schemaVersion,
            readOlderProfile,
            configure);

    public static IServiceCollection AddMySqlUserFolders<TKey>(
        this IServiceCollection services,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull =>
        RelationalUserDataRegistration.AddFolders<MySqlDataConnection, TKey>(
            services,
            MySqlUserDataSchema.GetDialect(),
            configure);
}
