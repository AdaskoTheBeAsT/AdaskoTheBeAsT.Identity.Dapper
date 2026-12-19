using System.Security.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubClaimCatalogStore : IJwtClaimCatalogStore
{
    public Task<IReadOnlyList<ClaimKindRecord>> GetClaimKindsAsync(
        bool includeInactive,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ClaimKindRecord>>([]);

    public Task<ClaimKindRecord> UpsertClaimKindAsync(
        ClaimKindUpsertRequest request,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<ClaimDefinitionRecord>> GetClaimDefinitionsAsync(
        string? claimKindName,
        bool includeInactive,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ClaimDefinitionRecord>>([]);

    public Task<ClaimDefinitionRecord> UpsertClaimDefinitionAsync(
        ClaimDefinitionUpsertRequest request,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<Claim>> FilterAccessTokenClaimsAsync(
        IReadOnlyList<Claim> candidateClaims,
        ISet<string>? allowedKindNames,
        CancellationToken cancellationToken) =>
        Task.FromResult(candidateClaims);

    public Task<IReadOnlyList<ResolvedClaimRecord>> GetUserClaimsForTransformationAsync(
        string userId,
        ISet<string>? allowedKindNames,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ResolvedClaimRecord>>([]);
}
