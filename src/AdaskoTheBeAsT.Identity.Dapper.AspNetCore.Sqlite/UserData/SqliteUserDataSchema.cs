using Dapper;
using Microsoft.Data.Sqlite;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.UserData;

public static class SqliteUserDataSchema
{
    public static Task ApplyProfilesAsync(SqliteConnection connection, CancellationToken cancellationToken = default)
        => ApplyAsync(connection, "IdentityUserProfiles.sql", cancellationToken);

    public static Task ApplyFoldersAsync(SqliteConnection connection, CancellationToken cancellationToken = default)
        => ApplyAsync(connection, "IdentityUserFolders.sql", cancellationToken);

    private static async Task ApplyAsync(SqliteConnection connection, string resource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var stream = typeof(SqliteUserDataSchema).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("The embedded user data schema was not found.");
        await using var disposeStream = stream.ConfigureAwait(false);
        using var reader = new StreamReader(stream, leaveOpen: true);
        var sql = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        var transaction = connection.BeginTransaction(deferred: false);
        await using var disposeTransaction = transaction.ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(sql, transaction: transaction, cancellationToken: cancellationToken))
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
