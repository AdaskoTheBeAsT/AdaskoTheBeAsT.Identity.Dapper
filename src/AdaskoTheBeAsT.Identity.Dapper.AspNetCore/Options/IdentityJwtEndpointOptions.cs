namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class IdentityJwtEndpointOptions
{
    public bool EnableRegistration { get; set; }

    public bool EnableMfaEndpoints { get; set; } = true;

    public bool EnableMfaSetupLinkEndpoints { get; set; }

    public bool EnableJwksEndpoint { get; set; }

    public string JwksPath { get; set; } = "/.well-known/jwks.json";

    public JwksKeyFilter JwksKeyFilter { get; set; } = JwksKeyFilter.All;
}
