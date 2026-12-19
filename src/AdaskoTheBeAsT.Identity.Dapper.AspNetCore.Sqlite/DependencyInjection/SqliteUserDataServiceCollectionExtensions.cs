using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.DependencyInjection;

public static class SqliteUserDataServiceCollectionExtensions
{
    public static IServiceCollection AddSqliteUserProfiles<TKey, TProfile>(
        this IServiceCollection services,
        Func<TProfile, bool> validate,
        int schemaVersion = 1,
        Func<int, JsonElement, TProfile>? readOlderProfile = null)
        where TKey : notnull
        where TProfile : class =>
        AddSqliteUserProfiles<TKey, TProfile>(services, validate, configure: null, schemaVersion, readOlderProfile);

    public static IServiceCollection AddSqliteUserProfiles<TKey, TProfile>(
        this IServiceCollection services,
        Func<TProfile, bool> validate,
        Action<UserDataStoreOptions>? configure,
        int schemaVersion = 1,
        Func<int, JsonElement, TProfile>? readOlderProfile = null)
        where TKey : notnull
        where TProfile : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schemaVersion);
        var config = RelationalUserDataConfig.Create(SqliteUserDataSchema.GetDialect(), BuildOptions(configure));
        return services.AddScoped<IUserProfileStore<TKey, TProfile>>(provider =>
            new RelationalUserProfileStore<TKey, TProfile>(
                CreateDatabase(provider, config),
                validate,
                schemaVersion,
                readOlderProfile));
    }

    public static IServiceCollection AddSqliteUserFolders<TKey>(this IServiceCollection services)
        where TKey : notnull =>
        AddSqliteUserFolders<TKey>(services, configure: null);

    public static IServiceCollection AddSqliteUserFolders<TKey>(
        this IServiceCollection services,
        Action<UserDataStoreOptions>? configure)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(services);
        var config = RelationalUserDataConfig.Create(SqliteUserDataSchema.GetDialect(), BuildOptions(configure));
        return services.AddScoped<IUserFolderStore<TKey>>(provider =>
            new RelationalUserFolderStore<TKey>(
                CreateDatabase(provider, config),
                provider.GetRequiredService<IEnumerable<IFolderEntityResolver<TKey>>>()));
    }

    private static RelationalUserDataDatabase CreateDatabase(IServiceProvider provider, RelationalUserDataConfig config)
    {
        var connectionProvider = provider.GetRequiredService<IIdentityDbConnectionProvider<SqliteConnection>>();
        return new RelationalUserDataDatabase(
            connectionProvider.Provide,
            config,
            SqliteUserDataSchema.EnableForeignKeysAsync,
            SqliteUserDataSchema.BeginTransactionAsync);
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
