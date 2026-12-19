using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySqlConnector.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnectorConnection = global::MySqlConnector.MySqlConnection;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySqlConnector.DependencyInjection;

public static class MySqlConnectorUserDataServiceCollectionExtensions
{
    public static IServiceCollection AddMySqlConnectorUserProfiles<TKey, TProfile>(
        this IServiceCollection services,
        Func<TProfile, bool> validate,
        int schemaVersion = 1,
        Func<int, JsonElement, TProfile>? readOlderProfile = null,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull
        where TProfile : class =>
        RelationalUserDataRegistration.AddProfiles<MySqlConnectorConnection, TKey, TProfile>(
            services,
            MySqlConnectorUserDataSchema.GetDialect(),
            validate,
            schemaVersion,
            readOlderProfile,
            configure);

    public static IServiceCollection AddMySqlConnectorUserFolders<TKey>(
        this IServiceCollection services,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull =>
        RelationalUserDataRegistration.AddFolders<MySqlConnectorConnection, TKey>(
            services,
            MySqlConnectorUserDataSchema.GetDialect(),
            configure);
}
