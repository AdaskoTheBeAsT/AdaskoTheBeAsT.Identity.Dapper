using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubSecurityToken : SecurityToken
{
    public override string Id => "stub-id";

    public override string Issuer => "https://stub.example.test";

    public override SecurityKey? SecurityKey => null;

    public override SecurityKey? SigningKey { get; set; }

    public override DateTime ValidFrom => DateTime.UtcNow.AddMinutes(-5);

    public override DateTime ValidTo => DateTime.UtcNow.AddMinutes(5);
}
