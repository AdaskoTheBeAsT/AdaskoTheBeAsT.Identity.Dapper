using System.Security.Cryptography;
using System.Text;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;

internal sealed class RelationalOpaqueAccessTokenStore(RelationalDatabase database) : IOpaqueAccessTokenStore
{
    private const string Partition = "access";
    private readonly string _table = database.Table(Partition);

    public Task StoreAsync(OpaqueAccessTokenRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        return database.WriteAsync(Partition, session => UpsertAsync(session, record), cancellationToken);
    }

    public Task<OpaqueAccessTokenRecord?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(tokenHash)
            ? Task.FromResult<OpaqueAccessTokenRecord?>(null)
            : database.ReadAsync(session => FindAsync(session, tokenHash), cancellationToken);

    public Task<bool> RevokeByJwtIdAsync(
        string jwtId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(jwtId))
        {
            return Task.FromResult(false);
        }

        return database.WriteAsync(
            Partition,
            async session =>
            {
                var bucket = ComputeJwtIdBucket(jwtId);
                var candidates = await session.QueryAsync(
                    $"SELECT row_key, payload FROM {_table} WHERE ordinal = @p0 AND revoked IS NULL",
                    static reader => (RowKey: reader.GetString(0), Record: RelationalRows.Deserialize<OpaqueAccessTokenRecord>(reader.GetString(1))),
                    bucket).ConfigureAwait(false);

                var revoked = false;
                foreach (var (rowKey, record) in candidates)
                {
                    if (string.Equals(record.JwtId, jwtId, StringComparison.Ordinal))
                    {
                        var affected = await RevokeAsync(session, "row_key", rowKey, nowUtc, reason).ConfigureAwait(false);
                        revoked = revoked || affected > 0;
                    }
                }

                return revoked;
            },
            cancellationToken);
    }

    public Task<int> RevokeSessionAsync(
        string sessionId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(sessionId)
            ? Task.FromResult(0)
            : database.WriteAsync(
                Partition,
                session => RevokeAsync(session, "scope_key", RelationalRows.Key(sessionId), nowUtc, reason),
                cancellationToken);

    public Task<int> RevokeAllUserTokensAsync(
        string userId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(userId)
            ? Task.FromResult(0)
            : database.WriteAsync(
                Partition,
                session => RevokeAsync(session, "owner_key", RelationalRows.Key(userId), nowUtc, reason),
                cancellationToken);

    public Task<int> PruneExpiredAsync(int batchSize, CancellationToken cancellationToken) =>
        RelationalRows.PruneAsync(database, Partition, batchSize, cancellationToken);

    private static int ComputeJwtIdBucket(string jwtId)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(jwtId));
        return BitConverter.ToInt32(digest, 0);
    }

    private async Task<OpaqueAccessTokenRecord?> FindAsync(RelationalSession session, string tokenHash)
    {
        var rows = await session.QueryAsync(
            $"SELECT payload, revoked, reason FROM {_table} WHERE row_key = @p0",
            static reader =>
            {
                var value = RelationalRows.Deserialize<OpaqueAccessTokenRecord>(reader.GetString(0));
                if (reader.IsDBNull(1))
                {
                    return value;
                }

                return value with
                {
                    RevokedAtUtc = new DateTimeOffset(reader.GetInt64(1), TimeSpan.Zero),
                    RevocationReason = reader.IsDBNull(2) ? null : reader.GetString(2),
                };
            },
            RelationalRows.Key(tokenHash)).ConfigureAwait(false);
        return rows.SingleOrDefault();
    }

    private async Task<int> UpsertAsync(RelationalSession session, OpaqueAccessTokenRecord record)
    {
        var key = RelationalRows.Key(record.TokenHash);
        await session.ExecuteAsync($"DELETE FROM {_table} WHERE row_key = @p0", key).ConfigureAwait(false);
        var inserted = await RelationalRows.InsertAsync(
            session,
            _table,
            key,
            record,
            record.ExpiresAtUtc.UtcTicks,
            new RelationalRows.IndexValues(
                Scope: RelationalRows.Key(record.SessionId),
                Owner: RelationalRows.Key(record.UserId),
                Ordinal: ComputeJwtIdBucket(record.JwtId))).ConfigureAwait(false);

        if (record.RevokedAtUtc is { } revoked)
        {
            await RevokeAsync(session, "row_key", key, revoked, record.RevocationReason).ConfigureAwait(false);
        }

        return inserted;
    }

    private Task<int> RevokeAsync(RelationalSession session, string column, string id, DateTimeOffset now, string? reason) =>
        session.ExecuteAsync(
            $"UPDATE {_table} SET revoked = @p1, reason = @p2 WHERE {column} = @p0 AND revoked IS NULL",
            id,
            now.UtcTicks,
            reason);
}
