using System;
using System.Collections.Generic;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.DependencyInjection;

public static class SqlServerUserDataServiceCollectionExtensions
{
    public static IServiceCollection AddSqlServerUserProfiles<TKey, TProfile>(
        this IServiceCollection services,
        Func<TProfile, bool> validate,
        int schemaVersion = 1,
        Func<int, JsonElement, TProfile>? readOlderProfile = null,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull
        where TProfile : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schemaVersion);
        var options = BuildOptions(configure);
        var config = SqlServerUserDataConfig.Create(options);
        return services.AddScoped<IUserProfileStore<TKey, TProfile>>(provider =>
            new SqlServerUserProfileStore<TKey, TProfile>(
                provider.GetRequiredService<IIdentityDbConnectionProvider<SqlConnection>>(),
                config,
                validate,
                schemaVersion,
                readOlderProfile));
    }

    public static IServiceCollection AddSqlServerUserFolders<TKey>(
        this IServiceCollection services,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = BuildOptions(configure);
        var config = SqlServerUserDataConfig.Create(options);
        return services.AddScoped<IUserFolderStore<TKey>>(provider =>
            new SqlServerUserFolderStore<TKey>(
                provider.GetRequiredService<IIdentityDbConnectionProvider<SqlConnection>>(),
                config,
                provider.GetRequiredService<IEnumerable<IFolderEntityResolver<TKey>>>()));
    }

    private static UserDataStoreOptions? BuildOptions(Action<UserDataStoreOptions>? configure)
    {
        if (configure is null)
        {
            return null;
        }

        var options = new UserDataStoreOptions();
        configure(options);
        return options;
    }
}
