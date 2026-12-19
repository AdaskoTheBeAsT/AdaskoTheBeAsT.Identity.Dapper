using System.Data.Common;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Microsoft.Extensions.DependencyInjection;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;

internal static class RelationalUserDataRegistration
{
    public static IServiceCollection AddProfiles<TConnection, TKey, TProfile>(
        IServiceCollection services,
        SqlDialect dialect,
        Func<TProfile, bool> validate,
        int schemaVersion,
        Func<int, JsonElement, TProfile>? readOlderProfile,
        Action<UserDataStoreOptions>? configure,
        Func<DbConnection, CancellationToken, Task>? afterOpen = null,
        Func<DbConnection, bool, CancellationToken, Task<DbTransaction>>? beginTransaction = null)
        where TConnection : DbConnection
        where TKey : notnull
        where TProfile : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schemaVersion);
        var config = RelationalUserDataConfig.Create(dialect, UserDataStoreHelper.BuildOptions(configure));
        return services.AddScoped<IUserProfileStore<TKey, TProfile>>(provider =>
            new RelationalUserProfileStore<TKey, TProfile>(
                CreateDatabase<TConnection>(provider, config, afterOpen, beginTransaction),
                validate,
                schemaVersion,
                readOlderProfile));
    }

    public static IServiceCollection AddFolders<TConnection, TKey>(
        IServiceCollection services,
        SqlDialect dialect,
        Action<UserDataStoreOptions>? configure,
        Func<DbConnection, CancellationToken, Task>? afterOpen = null,
        Func<DbConnection, bool, CancellationToken, Task<DbTransaction>>? beginTransaction = null)
        where TConnection : DbConnection
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(dialect);
        var config = RelationalUserDataConfig.Create(dialect, UserDataStoreHelper.BuildOptions(configure));
        return services.AddScoped<IUserFolderStore<TKey>>(provider =>
            new RelationalUserFolderStore<TKey>(
                CreateDatabase<TConnection>(provider, config, afterOpen, beginTransaction),
                provider.GetRequiredService<IEnumerable<IFolderEntityResolver<TKey>>>()));
    }

    private static RelationalUserDataDatabase CreateDatabase<TConnection>(
        IServiceProvider provider,
        RelationalUserDataConfig config,
        Func<DbConnection, CancellationToken, Task>? afterOpen,
        Func<DbConnection, bool, CancellationToken, Task<DbTransaction>>? beginTransaction)
        where TConnection : DbConnection
    {
        var connectionProvider = provider.GetRequiredService<IIdentityDbConnectionProvider<TConnection>>();
        return new RelationalUserDataDatabase(connectionProvider.Provide, config, afterOpen, beginTransaction);
    }
}
