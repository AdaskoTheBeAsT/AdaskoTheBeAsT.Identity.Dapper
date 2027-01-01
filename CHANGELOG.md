# Changelog

## 7.0.0 - Unreleased

### Breaking changes

- Aligned cryptographic defaults and runtime guardrails with the December 30, 2026 NIST/USG post-quantum statement and updated NIST Crypto Transitions Timelines (`crypto-status.json` v0.1.0). See [ADR 0002](docs/adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md).
- Changed `EcdsaSigningKey.Algorithm` default from `EcdsaSigningAlgorithm.ES256` to `EcdsaSigningAlgorithm.ES384` (NIST P-384) and `JwtSigningKeyConfigurationEntry.Algorithm` default from `"ES256"` to `"ES384"`.
- Marked `EcdsaSigningAlgorithm.ES256` with `[Obsolete]` (NIST deprecated ECDSA P-256 on December 30, 2026; disallowed for signing from January 1, 2028) and made active `ES256` signing fail closed at startup unless `EcdsaSigningKey.AllowDeprecatedAlgorithmForSigning = true` is explicitly set. Retiring `ES256` verification keys (`IsActiveSigningKey = false` or resource API validators) continue working without opt-in.
- Enforced exact NIST prime-field curve OID validation in `EcdsaSigningKey` (`1.2.840.10045.3.1.7` for P-256, `1.3.132.0.34` for P-384, `1.3.132.0.35` for P-521), rejecting non-NIST curves such as `secp256k1` or Brainpool even when bit lengths match.

### Added

- NIST-acceptable interim asymmetric algorithms: `EcdsaSigningAlgorithm.ES512` (NIST P-521), `RsaSigningAlgorithm.PS512`, `RsaSigningAlgorithm.RS384`, and `RsaSigningAlgorithm.RS512` (plus matching `JwtAlgorithmNames` constants and `JwtSigningKeyConfigurationEntry` bindings).
- Configurable RFC 6238 TOTP hash algorithm via `TotpHashAlgorithm` (`Sha1`, `Sha256`, `Sha512`) and `IdentityJwtMfaOptions.AuthenticatorHashAlgorithm` (default `Sha1` for consumer mobile app compatibility; `Sha256`/`Sha512` generate 32/64-byte secrets and emit `&algorithm=SHA256`/`&algorithm=SHA512` in `otpauth://` URIs ahead of NIST's December 31, 2030 HMAC-SHA1 cutoff).
- Architecture Decision Record [`docs/adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md`](docs/adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md) and December 30, 2026 review note on [ADR 0001](docs/adr/0001-defer-composite-mldsa-and-slh-dsa.md).

See the [7.0.0 migration guide](MIGRATION.md#migrating-from-6x-to-700) for upgrade steps.

## 6.0.0 - 2026-12-21

### Breaking changes

- Replaced flat `JwtSigningKeyDescriptor` and the closed `JwtKeyAlgorithm` enum with a polymorphic `JwtSigningKey` hierarchy (`MlDsaSigningKey`, `EcdsaSigningKey`, `RsaSigningKey`, `HmacSigningKey`, `CustomSigningKey`) plus `BindFromConfiguration` for `IConfiguration` binding.
- Changed `PreviousTokenHashKeys` from `IDictionary<string, string>` to `IList<TokenHashKeyDescriptor>` to carry per-key `TokenSecretHashAlgorithm` metadata.
- Changed `IJwtTokenGenerator` to async `GenerateAccessTokenAsync(JwtTokenDescriptorContext, CancellationToken = default)` to support store-backed opaque access tokens.
- Added `ResolveValidationKeys(string? kid, string? algorithm)` to `IJwtValidationKeysProvider` for strict per-`kid` algorithm binding.
- Widened SQL Server token/OTP hash columns (`[TokenHash]`, `[ReplacedByTokenHash]`, `[OtpCodeHash]`) from `CHAR(64)` to `VARCHAR(128)` and `[HashKeyId]` from `NVARCHAR(64)` to `NVARCHAR(128)`.
- Upgraded `Microsoft.IdentityModel.{Tokens,JsonWebTokens,Protocols.OpenIdConnect}` dependencies to `8.25.0`.

### Added

- First-class post-quantum **ML-DSA** (`ML-DSA-44`, `ML-DSA-65`, `ML-DSA-87`, NIST FIPS 204 / IETF RFC 9964) JWT signing and verification via `MlDsaSigningKey`, supporting PKCS#8/SPKI PEM, 32-byte private seeds / raw public keys, RFC 9964 `kty: "AKP"` JWKs, and X.509 certificates, with fail-fast startup validation on hosts where `MLDsa.IsSupported` is `false`.
- Strict **per-`kid` algorithm binding** in `JwtBearerValidationPostConfigureOptions` and `DefaultJwtValidationKeysProvider` so mixed-algorithm rolling migrations (e.g., `ES256` to `ML-DSA-65`) cannot be downgraded or confused across keys.
- Decoupled custom key provider support (`UseCustomKeyProviders`, `AddSigningCredentialsProvider<T>()`, `AddValidationKeysProvider<T>()`) for KMS/HSM/custom signing backends.
- Programmatic `IJwtJwksProvider` (emitting public RFC 9964 `AKP`, `EC`, and `RSA` JWKs while stripping private material and symmetric keys) and an opt-in JWKS endpoint on `MapIdentityJwtApi` (`EnableJwksEndpoint`, `JwksPath`, `JwksKeyFilter`).
- Configurable symmetric secret hashing (`TokenSecretHashAlgorithm`: `HMACSHA256`, `HMACSHA384`, `HMACSHA512`, `HMACSHA3_256`, `HMACSHA3_384`, `HMACSHA3_512`) with algorithm-versioned key IDs, backward-compatible verification of legacy 5.x bare key IDs, and configurable opaque token entropy (`OpaqueTokenByteCount`).
- Store-backed **opaque (reference) bearer access tokens** (`AccessTokenFormat.Opaque`, `AccessTokenValidationMode`: `Automatic`/`JwtOnly`/`OpaqueOnly`/`JwtOrOpaque`) with `InMemory`, `DistributedCache`, `SqlServer`, and `Relational` (PostgreSQL, SQLite, MySQL, Oracle) persistence stores, full revocation integration, and expired-row cleanup.
- Multi-database support for typed user profiles (`IUserProfileStore<TKey, TProfile>`) and private nested folders (`IUserFolderStore<TKey>`) across SQL Server, PostgreSQL, MySQL (`MySql.Data` and `MySqlConnector`), Oracle, and SQLite, including `UserDataKeyType`, `UserDataStoreOptions`, schema helpers, and bundled SQL migration scripts in every provider package.
- Architecture Decision Record [`docs/adr/0001-defer-composite-mldsa-and-slh-dsa.md`](docs/adr/0001-defer-composite-mldsa-and-slh-dsa.md) documenting the deferral of Composite ML-DSA and SLH-DSA.

See the [6.0.0 migration guide](MIGRATION.md#migrating-from-5x-to-600) for upgrade steps.

## 5.2.0 - Unreleased

### Added

- `AdaskoTheBeAsT.Identity.Dapper.AspNetCore` adds opt-in Minimal API JWT issuance, standalone token validation, refresh rotation with replay detection, token and session revocation, MFA (authenticator TOTP, email, SMS, and recovery codes), and claim catalogs.
- JWT persistence packages and schema scripts cover SQL Server, PostgreSQL, SQLite, Oracle, and MySQL with either driver. They store refresh sessions, MFA challenges, revocations, and claim catalogs.
- `AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite` adds independent opt-ins for typed, versioned JSON user profiles and private nested folders with access-checked shortcuts to app entities.
- `AdaskoTheBeAsT.Identity.Dapper.MySqlConnector` generates stores using `MySqlConnector.MySqlConnection` and the existing MySQL schemas. Both MySQL generator packages include their respective drivers.
- Angular and React sample apps demonstrate JWT and MFA against a local SQLite API. The sample API also exposes profile and folder examples.

### Upgrade notes

- The shared runtime targets `netstandard2.0`, `net10.0`, and `net11.0`; the ASP.NET Core packages target .NET 10 and .NET 11. The generators require a Roslyn 5.12 or later compiler host, supplied by the .NET 11 SDK.
- The Oracle generator now uses `AdaskoTheBeAsT.Dapper.Oracle`. Update package references and imports in custom Oracle code.
- The example Web API uses built-in dependency injection and the JWT package. It adds `/auth/*` and keeps the form-encoded `POST /api/token` endpoint; MFA challenges must be completed through `/auth/login/mfa`.
- Existing Identity tables do not need a schema migration for this release. Apply the separate migrations only for the JWT or SQLite user-data stores you enable.

See the [5.2.0 migration guide](MIGRATION.md#migrating-from-5x-to-520) for upgrade and rollout steps.

## 5.1.0 - 2026-10-25

- Fixed NuGet packaging and updated dependencies.
- Added Oracle type mapper and shared generator configuration tests.

## 5.0.0 - 2026-10-04

### Breaking changes

- Upgrade the runtime and provider packages together and rebuild consumers. User, role, and token writes require regenerated concurrency-aware SQL.
- Stores own concurrency-stamp rotation. Stale updates and deletes return `ConcurrencyFailure` rather than overwriting newer data.
- Generated SQL requires C# 11 or later. The runtime remains `netstandard2.0`.
- Eligible custom and inherited Identity properties are now persisted. Add their database columns or exclude them with `[NotMapped]`.
- The example API requires authenticated administration. Public registration cannot assign roles; JWT subjects use immutable user IDs and refresh tokens are single-use. Its public demo signing key must be overridden for real deployments.
- The example role-list endpoint returns a page (100 roles by default, at most 1000). Refresh-token retention is bounded and can evict the oldest outstanding token. Direct `TokenService` construction now requires a `TimeProvider`; unused refresh-token model fields were removed.

### Performance

- Added asynchronous database-side user and role paging with bounded page sizes and mapped ID ordering. Existing `Users`/`Roles` LINQ collections remain eager for compatibility.
- Bounded the example's isolated refresh-token store to a configurable capacity, defaulting to 10,000, with atomic consumption, expiry cleanup, disposal, and no retained access-token JWTs.
- Cached up to 64 null-aware materializer plans per entity type, with compiled null setters and invalidation when the Dapper type map changes.
- Batched user claim additions and removals across all five providers, preserving typed custom properties and a legacy per-claim fallback.

### Fixed

- Recovery-code replay, concurrent redemption, and empty-code acceptance.
- Database-null stamp materialization, roleless-user enumeration, custom mappings, inherited properties, and semantic key-type resolution.
- Runtime package dependencies and clean-package consumer loading.
- MySQL repeated token writes with `UseAffectedRows=true`, including null and empty values.
- Oracle named binding, claim-replacement parameters, scoped-login lookup, and escaped custom-property identifiers.
- Invalid password-token requests returning HTTP 500 instead of HTTP 400.
- Generated raw SQL literals now preserve all C# line breaks, including U+0085, U+2028, and U+2029.
- Example API startup rejects the public demo signing key outside `Development`.

### Development

- Expanded generator compilation, provider contract, authentication, and package-consumer tests.
- Microsoft.Testing.Platform and provider-specific CI validation.

See the [4.x to 5.0.0 migration guide](MIGRATION.md#migrating-from-4x-to-500).
