using System;
using System.Threading;
using System.Threading.Tasks;
using Dapper;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Internal;

internal static class SqlServerStoreExecutor
{
    public static string BuildExpiresAtPruneSql(string qualifiedTable) =>
        $"DELETE TOP (@BatchSize) FROM {qualifiedTable} WHERE [ExpiresAtUtc] <= @NowUtc;";

    public static async Task<int> ExecuteAsync(
        ISqlServerJwtConnectionFactory connectionFactory,
        string sql,
        object parameters,
        CancellationToken cancellationToken)
    {
        var connection = connectionFactory.CreateConnection();
        await using (connection.ConfigureAwait(false))
        {
            await SqlServerJwtConnectionFactory.EnsureOpenAsync(connection, cancellationToken).ConfigureAwait(false);
            return await connection.ExecuteAsync(
                    new CommandDefinition(sql, parameters, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }
    }

    public static async Task<T?> QuerySingleOrDefaultAsync<T>(
        ISqlServerJwtConnectionFactory connectionFactory,
        string sql,
        object parameters,
        CancellationToken cancellationToken)
    {
        var connection = connectionFactory.CreateConnection();
        await using (connection.ConfigureAwait(false))
        {
            await SqlServerJwtConnectionFactory.EnsureOpenAsync(connection, cancellationToken).ConfigureAwait(false);
            return await connection.QuerySingleOrDefaultAsync<T>(
                    new CommandDefinition(sql, parameters, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }
    }

    public static Task<int> PruneExpiredAsync(
        ISqlServerJwtConnectionFactory connectionFactory,
        TimeProvider timeProvider,
        string sql,
        int batchSize,
        CancellationToken cancellationToken)
    {
        if (batchSize <= 0)
        {
            return Task.FromResult(0);
        }

        return ExecuteAsync(
            connectionFactory,
            sql,
            new { BatchSize = batchSize, NowUtc = timeProvider.GetUtcNow() },
            cancellationToken);
    }

    public static Task<int> RevokeSessionAsync(
        ISqlServerJwtConnectionFactory connectionFactory,
        string qualifiedTable,
        string sessionId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return Task.FromResult(0);
        }

        var sql = $"UPDATE {qualifiedTable} SET [RevokedAtUtc] = @NowUtc, [RevocationReason] = @Reason WHERE [SessionId] = @SessionId AND [RevokedAtUtc] IS NULL;";
        return ExecuteAsync(
            connectionFactory,
            sql,
            new { SessionId = sessionId, NowUtc = nowUtc, Reason = reason },
            cancellationToken);
    }
}
