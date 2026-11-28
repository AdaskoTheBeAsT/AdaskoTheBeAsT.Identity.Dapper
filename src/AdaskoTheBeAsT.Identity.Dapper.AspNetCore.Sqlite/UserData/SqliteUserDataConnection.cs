using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.UserData;

internal static class SqliteUserDataConnection
{
    internal static Task EnableForeignKeysAsync(SqliteConnection connection, CancellationToken cancellationToken)
        => connection.ExecuteAsync(new CommandDefinition("PRAGMA foreign_keys = ON", cancellationToken: cancellationToken));

    internal static async Task<SqliteConnection> OpenAsync(
        IIdentityDbConnectionProvider<SqliteConnection> connectionProvider,
        CancellationToken cancellationToken)
    {
        var connection = connectionProvider.Provide();
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await EnableForeignKeysAsync(connection, cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static object UserKey<TKey>(TKey key)
        where TKey : notnull
        => key is Guid guid ? guid.ToString("D") : key;
}
