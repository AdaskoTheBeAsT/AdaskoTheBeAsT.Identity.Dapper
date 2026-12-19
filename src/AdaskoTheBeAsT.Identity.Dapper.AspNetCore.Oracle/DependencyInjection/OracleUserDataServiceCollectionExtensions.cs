using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Oracle.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Microsoft.Extensions.DependencyInjection;
using Oracle.ManagedDataAccess.Client;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Oracle.DependencyInjection;

public static class OracleUserDataServiceCollectionExtensions
{
    public static IServiceCollection AddOracleUserProfiles<TKey, TProfile>(
        this IServiceCollection services,
        Func<TProfile, bool> validate,
        int schemaVersion = 1,
        Func<int, JsonElement, TProfile>? readOlderProfile = null,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull
        where TProfile : class =>
        RelationalUserDataRegistration.AddProfiles<OracleConnection, TKey, TProfile>(
            services,
            OracleUserDataSchema.GetDialect(),
            validate,
            schemaVersion,
            readOlderProfile,
            configure);

    public static IServiceCollection AddOracleUserFolders<TKey>(
        this IServiceCollection services,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull =>
        RelationalUserDataRegistration.AddFolders<OracleConnection, TKey>(
            services,
            OracleUserDataSchema.GetDialect(),
            configure);
}
