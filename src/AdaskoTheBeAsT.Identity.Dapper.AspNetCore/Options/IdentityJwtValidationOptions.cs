using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public class IdentityJwtValidationOptions
{
    public string AuthenticationScheme { get; set; } = JwtBearerDefaults.AuthenticationScheme;

    public string Issuer { get; set; } = string.Empty;

    public IList<string> Audiences { get; } = new List<string>();

    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromSeconds(30);

    public RevocationFailureMode FailureMode { get; set; } = RevocationFailureMode.FailClosed;

    public bool MapInboundClaims { get; set; }

    public bool UseCustomKeyProviders { get; set; }

    public AccessTokenValidationMode AccessTokenValidationMode { get; set; } = AccessTokenValidationMode.Automatic;

    public string OpaqueAccessTokenPrefix { get; set; } = "oat_";

    public TokenSecretHashAlgorithm TokenHashAlgorithm { get; set; } = TokenSecretHashAlgorithm.HmacSha256;

    public string? TokenHashKey { get; set; }

    public string TokenHashKeyId { get; set; } = "default";

    public IList<TokenHashKeyDescriptor> PreviousTokenHashKeys { get; } = new List<TokenHashKeyDescriptor>();

    public bool AllowUnkeyedSha256InDevelopment { get; set; }

    public int OpaqueTokenByteCount { get; set; } = 32;

    public int InMemoryOpaqueAccessTokenCapacity { get; set; } = 50_000;

    public IList<JwtSigningKey> SigningKeys { get; } = new List<JwtSigningKey>();

    public IdentityJwtClaimKindOptions ClaimKinds { get; } = new();

    public void AddPreviousTokenHashKey(
        string keyId,
        string key,
        TokenSecretHashAlgorithm algorithm = TokenSecretHashAlgorithm.HmacSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        PreviousTokenHashKeys.Add(
            new TokenHashKeyDescriptor
            {
                KeyId = keyId,
                Key = key,
                Algorithm = algorithm,
            });
    }
}
