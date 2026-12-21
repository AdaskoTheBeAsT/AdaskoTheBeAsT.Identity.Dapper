using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubSigningCredentialsProvider : IJwtSigningCredentialsProvider
{
    public SigningCredentials GetSigningCredentials() =>
        throw new NotSupportedException("Stub provider does not issue signing credentials.");
}
