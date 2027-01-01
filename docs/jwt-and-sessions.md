# JWT issuance, sessions, and resource APIs

Use `AdaskoTheBeAsT.Identity.Dapper.AspNetCore` when your application owns password sign-in and needs bearer tokens. The package uses ASP.NET Core Identity's `UserManager<TUser>` and `SignInManager<TUser>`; it does not require this repository's generated stores. It is not an OAuth/OIDC authorization server and does not supply discovery, federation, or consent endpoints.

## Add an issuer to an Identity app

Install `AdaskoTheBeAsT.Identity.Dapper.AspNetCore` for .NET 10 or .NET 11. Register your Identity user store, `SignInManager<TUser>`, and token providers first. For example, `AddIdentityCore<TUser>()` needs `.AddSignInManager().AddDefaultTokenProviders()` explicitly. Register Data Protection when you use authenticator enrollment.

```csharp
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Authorization;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Endpoints;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

builder.Services.AddDataProtection();
var issuer = builder.Services.AddIdentityJwtApi<ApplicationUser>(options =>
{
    options.Issuer = "https://auth.example.com";
    options.Audiences.Add("https://api.example.com");
    options.TokenHashKey = builder.Configuration["Auth:TokenHashKey"];
    options.SigningKeys.Add(new EcdsaSigningKey
    {
        Kid = "signing-1",
        Algorithm = EcdsaSigningAlgorithm.ES384,
        Pem = builder.Configuration["Auth:PrivatePem"],
        IsActiveSigningKey = true,
    });
}).AddMfaQrCodeSvg();

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("mfa", policy => policy.RequireMfaAssurance());

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapGroup("/api/auth").MapIdentityJwtApi<ApplicationUser>();
app.MapGet("/api/private", () => Results.Ok()).RequireAuthorization();
app.MapPost("/api/sensitive-action", () => Results.NoContent()).RequireAuthorization("mfa");
```

This example uses in-memory JWT stores. Select [shared persistence](jwt-persistence.md) before deploying multiple instances. Public registration, setup-link, and JWKS routes are **off by default**; MFA routes are on. The prefix is yours to choose: the runnable sample uses `/api/auth`; the existing SQL Server Web API example uses `/auth`, plus the legacy form-encoded `/api/token`.

## Post-quantum ML-DSA signing (FIPS 204 / RFC 9964)

`AdaskoTheBeAsT.Identity.Dapper.AspNetCore` supports first-class post-quantum JWT signing and verification using **ML-DSA-44**, **ML-DSA-65** (recommended default), and **ML-DSA-87**. ML-DSA requires an OS cryptographic provider where `System.Security.Cryptography.MLDsa.IsSupported` is `true` (Windows 11 / Windows Server 2025 with PQC CNG support, or Linux with OpenSSL 3.5+). Startup fails fast with a descriptive error if an `MlDsaSigningKey` is configured on an unsupported host.

`MlDsaSigningKey` accepts four key material formats:

- **PEM** (`Pem`): PKCS#8 private key or SubjectPublicKeyInfo (`PUBLIC KEY`) PEM.
- **Raw seed / public key bytes** (`PrivateSeed` / `PrivateSeedBase64Url`, `PublicKey` / `PublicKeyBase64Url`): 32-byte ML-DSA seed (`MLDsa.ImportMLDsaPrivateSeed`) or raw public key bytes (`MLDsa.ImportMLDsaPublicKey`).
- **RFC 9964 JWK** (`Jwk` / `JwkJson`): `kty: "AKP"` JSON Web Key containing `alg`, `pub`, and (for signing) `priv`.
- **X.509 certificate** (`Certificate`): `X509Certificate2` carrying an ML-DSA key.

```csharp
options.SigningKeys.Add(new MlDsaSigningKey
{
    Kid = "pqc-2026-01",
    Algorithm = MlDsaSigningAlgorithm.MLDsa65,
    PrivateSeedBase64Url = builder.Configuration["Auth:MlDsa65SeedBase64Url"],
    IsActiveSigningKey = true,
});
```

### Rolling classical-to-post-quantum key rotation

Every configured key binds its `Kid` strictly to its declared `AlgorithmName`. During validation, tokens claiming `kid: "pqc-2026-01"` are verified **only** with `ML-DSA-65`, and tokens claiming `kid: "es256-2025"` are verified **only** with `ES256`, preventing algorithm confusion or downgrade across mixed key sets.

To migrate from `ES256` to `ML-DSA-65` without downtime:

1. Add the `MlDsaSigningKey` (public verification material) to all resource APIs alongside the active `EcdsaSigningKey`.
2. Add the `MlDsaSigningKey` with `IsActiveSigningKey = true` on the issuer and set `IsActiveSigningKey = false` on the previous `EcdsaSigningKey`.
3. After the access-token lifetime plus clock skew elapses, remove the retired `EcdsaSigningKey`.

### NIST December 2026 timelines, `ES256` deprecation, and CNSA 2.0

Following NIST's December 30, 2026 post-quantum guidance (see [ADR 0002](adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md)):

- **Recommended primary signing:** `ML-DSA-65` (NIST default) or `ML-DSA-87` (CNSA 2.0).
- **Valid classical interim algorithms (NIST Acceptable through Dec 31, 2028):** `ES384` (NIST P-384, default for `EcdsaSigningKey` and `JwtSigningKeyConfigurationEntry`), `ES512` (NIST P-521), and RSA >= 2048 bits (`PS256`, `PS384`, `PS512`, `RS256`, `RS384`, `RS512`; use >= 3072-bit RSA + `PS384`/`RS384` for CNSA 1.0). `EcdsaSigningKey` enforces exact NIST prime-field curve OIDs and rejects non-NIST curves such as `secp256k1` or Brainpool.
- **Deprecated `ES256` (NIST P-256):** Marked `[Obsolete]` and blocked for active signing by default. Retiring `ES256` verification keys (`IsActiveSigningKey = false`) continue to verify without opt-in. To temporarily continue active `ES256` signing during transition prior to January 1, 2028, set `AllowDeprecatedAlgorithmForSigning = true`.
- **CNSA 2.0 deployment profile:** Configure `MlDsaSigningAlgorithm.MLDsa87` (or `AccessTokenFormat.Opaque`), `TokenSecretHashAlgorithm.HmacSha384` or `HmacSha512` (>= 48 / 64 bytes key material), `OpaqueTokenByteCount >= 32`, and `TotpHashAlgorithm.Sha512` (or `Sha256` where supported by authenticator clients).

> **Header size note:** `ML-DSA-65` signatures are ~3,309 bytes raw (~4.4 KB Base64Url in a JWT). Verify that reverse proxies, CDNs, and gateways allow at least 8–16 KB request headers, or use [opaque access tokens](#opaque-reference-access-tokens) if header budgets are tight.
>
> For the December 30, 2026 NIST algorithm alignment decision, see [ADR 0002](adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md); for why Composite ML-DSA and SLH-DSA remain deferred, see [ADR 0001](adr/0001-defer-composite-mldsa-and-slh-dsa.md).

## Configuration binding, custom key providers, and JWKS

- **`IConfiguration` binding:** Use `options.BindFromConfiguration(builder.Configuration.GetSection("IdentityJwt"))` to bind polymorphic `SigningKeys` entries based on their `"Algorithm"` value (`ML-DSA-44`, `ML-DSA-65`, `ML-DSA-87`, `ES256`, `ES384`, `ES512`, `PS256`, `PS384`, `PS512`, `RS256`, `RS384`, `RS512`, `HS256`, `HS384`, `HS512`).
- **Custom KMS/HSM providers:** Register `IJwtSigningCredentialsProvider` / `IJwtValidationKeysProvider` via `AddSigningCredentialsProvider<T>()` / `AddValidationKeysProvider<T>()` and set `options.UseCustomKeyProviders = true`, or supply a `CustomSigningKey` entry.
- **Public JWKS:** Inject `IJwtJwksProvider` to build public RFC 9964 (`kty: "AKP"`) and classical (`EC`/`RSA`) JWK sets programmatically (private key parameters and symmetric `HS*` keys are never exported). To expose an HTTP endpoint, enable it on `MapIdentityJwtApi`:

```csharp
app.MapGroup("/api/auth").MapIdentityJwtApi<ApplicationUser>(endpoints =>
{
    endpoints.EnableJwksEndpoint = true;
    endpoints.JwksPath = "/.well-known/jwks.json";
    endpoints.JwksKeyFilter = JwksKeyFilter.All; // or ClassicalOnly / PostQuantumOnly
});
```

## Quantum-safe token hashing and entropy

Refresh tokens, opaque access tokens, MFA challenge tokens, and short OTP codes are hashed before storage using `ITokenSecretHasher` (`HmacTokenSecretHasher`):

- Configure `options.TokenHashAlgorithm` with `HmacSha256` (default), `HmacSha384`, `HmacSha512`, `HmacSha3_256`, `HmacSha3_384`, or `HmacSha3_512`. Minimum key sizes scale with the algorithm (32 bytes for 256-bit, 48 bytes for 384-bit, 64 bytes for 512-bit).
- Stored hash key IDs are algorithm-versioned (`<alg-prefix>:<logicalKeyId>`, e.g., `hmac-sha3-256:k2`). Retain prior keys in `options.PreviousTokenHashKeys` as `TokenHashKeyDescriptor` entries during rotation. Legacy 5.x bare key IDs continue to verify cleanly.
- Configure `options.OpaqueTokenByteCount` (default `32`, minimum `16`) to adjust generated opaque secret entropy.

## Opaque (reference) access tokens

If you want short, fixed-size bearer tokens with zero asymmetric cryptography on the HTTP wire and immediate server-side revocation without JWT signature overhead, enable store-backed opaque access tokens:

```csharp
// Issuer:
builder.Services.AddIdentityJwtApi<ApplicationUser>(options =>
{
    options.Issuer = "https://auth.example.com";
    options.Audiences.Add("https://api.example.com");
    options.AccessTokenFormat = AccessTokenFormat.Opaque;
    options.TokenHashAlgorithm = TokenSecretHashAlgorithm.HmacSha3_256;
    options.TokenHashKey = builder.Configuration["Auth:TokenHashKey"];
    options.UseCustomKeyProviders = true; // SigningKeys are not needed for OpaqueOnly mode
});

// Separate resource API validating opaque tokens (or both during migration):
builder.Services.AddIdentityJwtValidation(options =>
{
    options.Issuer = "https://auth.example.com";
    options.Audiences.Add("https://api.example.com");
    options.AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly; // or JwtOrOpaque
    options.TokenHashAlgorithm = TokenSecretHashAlgorithm.HmacSha3_256;
    options.TokenHashKey = builder.Configuration["Auth:TokenHashKey"];
});
```

Connect both issuer and resource API to the same `IOpaqueAccessTokenStore` (`InMemory` by default, `AddDistributedCacheOpaqueAccessTokenStore()`, `AddSqlServerJwtStores` / `AddSqlServerTokenRevocationStore`, or any relational provider). Use `AccessTokenValidationMode.JwtOrOpaque` on validators during a rolling cutover between JWT and opaque access tokens.

## How sessions work

1. `POST /login` either issues tokens or returns an MFA challenge. [Complete the challenge](mfa.md) before treating the user as signed in.
2. Send `Authorization: Bearer <accessToken>` to protected API endpoints.
3. `POST /refresh` with `{ "refreshToken": "…" }`. Atomically replace both tokens in the client with the response. The `sid` stays the same, but the refresh token is single-use.
4. A known consumed token replay revokes its session family, including current refresh tokens, opaque access tokens, and bearer JWT access through the shared revocation store. A client must not race refresh requests or blindly retry an ambiguous refresh failure.
5. `POST /revoke` with a bearer access token. It returns `204`. Clear local session state when signing out.

| Revoke scope | What it affects |
| --- | --- |
| `Token` | This access token (`jti`). Its refresh session remains valid. |
| `Session` (default) | The current session (`sid`) and its refresh family. |
| `AllSessions` | The user's existing refresh sessions and access tokens issued up to the revocation cutoff (`sub`). `updateSecurityStamp: true` also requests Identity security-stamp rotation. |

By default, access tokens last 15 minutes, refresh tokens 14 days, and the absolute session cap is 30 days. Identity account and security-stamp checks can invalidate refresh before expiry. An access token is not checked against Identity on every resource request; use revocation when immediate invalidation matters.

## Validate in a separate resource API

Install the core ASP.NET Core package, not the Identity generator. Match the issuer, audience, algorithm, and `kid`. Give the resource service public verification keys only, not issuer private keys (or token-hash keys unless validating opaque access tokens).

```csharp
var validator = builder.Services.AddIdentityJwtValidation(options =>
{
    options.Issuer = "https://auth.example.com";
    options.Audiences.Add("https://api.example.com");
    options.SigningKeys.Add(new MlDsaSigningKey
    {
        Kid = "pqc-2026-01",
        Algorithm = MlDsaSigningAlgorithm.MLDsa65,
        Pem = builder.Configuration["Auth:PublicPem"],
        IsActiveSigningKey = false,
    });
});
```

Add authentication and authorization middleware as in the issuer. Connect the validator to the **same revocation backend** (and opaque access token store, if using opaque mode) as the issuer; the default in-memory validator cannot observe revocations from another process. `FailureMode = RevocationFailureMode.FailClosed` (default) rejects tokens when the revocation backend cannot be checked. `FailOpen` preserves availability at the cost of potentially accepting a revoked token during an outage. Claim transformation is separate and opt-in; see [claim catalogs](claim-catalog.md).

## Before production

- Use TLS and restrict origins. Keep signing keys, token-hash keys, and Data Protection keys private. Use at least 32 bytes of random key material for 256-bit HMAC (48 bytes for 384-bit, 64 bytes for 512-bit).
- Prefer asymmetric signing (`ML-DSA-*`, `ES*`, `RS*`, or `PS*`) when services validate independently. Symmetric `HS*` keys can also sign. For signing rotation, publish the new verification key before switching the issuer, keep the old key for the access-token lifetime plus skew, then remove it. Assign distinct `kid` values and one active issuer key.
- Token hashes use a separate HMAC key. If rotating key material or upgrading `TokenHashAlgorithm`, retain prior keys in `PreviousTokenHashKeys` with their former `KeyId` and `Algorithm` while records signed with those keys still need to be recognized.
- Apply rate limits and Identity lockout appropriate to your app; MFA resend limits are not a substitute for global or per-account controls. Public signup is opt-in and does not send an email confirmation by itself.
- Use a shared Data Protection key ring with consistent application isolation across issuer replicas. Run schema migrations before rollout and check your readiness and outage behavior.

Next: [MFA](mfa.md) · [API reference](auth-api.md) · [browser integration](browser-integration.md).
