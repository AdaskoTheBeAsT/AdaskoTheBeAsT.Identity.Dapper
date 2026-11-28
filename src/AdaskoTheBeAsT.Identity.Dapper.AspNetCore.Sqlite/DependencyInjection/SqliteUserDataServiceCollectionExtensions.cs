using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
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
        where TProfile : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schemaVersion);
        return services.AddScoped<IUserProfileStore<TKey, TProfile>>(provider =>
            new SqliteUserProfileStore<TKey, TProfile>(
                provider.GetRequiredService<IIdentityDbConnectionProvider<SqliteConnection>>(),
                validate,
                schemaVersion,
                readOlderProfile));
    }

    public static IServiceCollection AddSqliteUserFolders<TKey>(this IServiceCollection services)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddScoped<IUserFolderStore<TKey>, SqliteUserFolderStore<TKey>>();
    }
}
