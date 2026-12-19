using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubOpaqueAccessTokenStore : IOpaqueAccessTokenStore
{
    public Task StoreAsync(
        OpaqueAccessTokenRecord record,
        CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<OpaqueAccessTokenRecord?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken) =>
        Task.FromResult<OpaqueAccessTokenRecord?>(null);

    public Task<bool> RevokeByJwtIdAsync(
        string jwtId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task<int> RevokeSessionAsync(
        string sessionId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken) =>
        Task.FromResult(0);

    public Task<int> RevokeAllUserTokensAsync(
        string userId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken) =>
        Task.FromResult(0);

    public Task<int> PruneExpiredAsync(
        int batchSize,
        CancellationToken cancellationToken) =>
        Task.FromResult(0);
}
