using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Mfa;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubMfaRequirementPolicy : IMfaRequirementPolicy<TestUser>
{
    public Task<bool> IsMfaRequiredAsync(
        TestUser user,
        CancellationToken cancellationToken) =>
        Task.FromResult(false);
}
