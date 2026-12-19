using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubCustomSecurityKey : SecurityKey
{
    public override int KeySize => 256;
}
