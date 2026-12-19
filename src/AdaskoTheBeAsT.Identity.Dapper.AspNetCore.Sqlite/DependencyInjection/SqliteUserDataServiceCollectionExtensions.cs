using System.Text.Json;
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
        where TProfile : class =>
        RelationalUserDataRegistration.AddProfiles<SqliteConnection, TKey, TProfile>(
            services,
            SqliteUserDataSchema.GetDialect(),
            validate,
            schemaVersion,
            readOlderProfile,
            configure,
            SqliteUserDataSchema.EnableForeignKeysAsync,
            SqliteUserDataSchema.BeginTransactionAsync);

    public static IServiceCollection AddSqliteUserFolders<TKey>(this IServiceCollection services)
        where TKey : notnull =>
        AddSqliteUserFolders<TKey>(services, configure: null);

    public static IServiceCollection AddSqliteUserFolders<TKey>(
        this IServiceCollection services,
        Action<UserDataStoreOptions>? configure)
        where TKey : notnull =>
        RelationalUserDataRegistration.AddFolders<SqliteConnection, TKey>(
            services,
            SqliteUserDataSchema.GetDialect(),
            configure,
            SqliteUserDataSchema.EnableForeignKeysAsync,
            SqliteUserDataSchema.BeginTransactionAsync);
}
