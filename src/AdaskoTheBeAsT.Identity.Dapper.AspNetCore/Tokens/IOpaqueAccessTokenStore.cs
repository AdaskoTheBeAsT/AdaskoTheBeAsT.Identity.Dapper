using System;
using System.Threading;
using System.Threading.Tasks;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

public interface IOpaqueAccessTokenStore
{
    Task StoreAsync(
        OpaqueAccessTokenRecord record,
        CancellationToken cancellationToken);

    Task<OpaqueAccessTokenRecord?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken);

    Task<bool> RevokeByJwtIdAsync(
        string jwtId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken);

    Task<int> RevokeSessionAsync(
        string sessionId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken);

    Task<int> RevokeAllUserTokensAsync(
        string userId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken);

    Task<int> PruneExpiredAsync(
        int batchSize,
        CancellationToken cancellationToken);
}
