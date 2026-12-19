using System.Security.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubClaimsProvider : IJwtClaimsProvider<TestUser>
{
    public Task<IReadOnlyList<Claim>> GetClaimsAsync(
        TestUser user,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Claim>>([]);
}
