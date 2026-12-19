using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySqlConnector.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using global::MySqlConnector;
using Microsoft.Extensions.DependencyInjection;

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
        where TProfile : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schemaVersion);
        var config = RelationalUserDataConfig.Create(MySqlConnectorUserDataSchema.GetDialect(), BuildOptions(configure));
        return services.AddScoped<IUserProfileStore<TKey, TProfile>>(provider =>
            new RelationalUserProfileStore<TKey, TProfile>(
                CreateDatabase(provider, config),
                validate,
                schemaVersion,
                readOlderProfile));
    }

    public static IServiceCollection AddMySqlConnectorUserFolders<TKey>(
        this IServiceCollection services,
        Action<UserDataStoreOptions>? configure = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(services);
        var config = RelationalUserDataConfig.Create(MySqlConnectorUserDataSchema.GetDialect(), BuildOptions(configure));
        return services.AddScoped<IUserFolderStore<TKey>>(provider =>
            new RelationalUserFolderStore<TKey>(
                CreateDatabase(provider, config),
                provider.GetRequiredService<IEnumerable<IFolderEntityResolver<TKey>>>()));
    }

    private static RelationalUserDataDatabase CreateDatabase(IServiceProvider provider, RelationalUserDataConfig config)
    {
        var connectionProvider = provider.GetRequiredService<IIdentityDbConnectionProvider<MySqlConnection>>();
        return new RelationalUserDataDatabase(connectionProvider.Provide, config);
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
