# Migration guide

## Migrating from 6.x to 7.0.0

Version `7.0.0` aligns `AdaskoTheBeAsT.Identity.Dapper.AspNetCore` with the December 30, 2026 NIST/USG post-quantum statement and NIST Crypto Transitions Timelines (`crypto-status.json` v0.1.0). See [ADR 0002](docs/adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md) for the full rationale and algorithm timeline table.

**No database schema changes are required** when upgrading from `6.0.0` to `7.0.0`.

### 1. Review ECDSA defaults and deprecated `ES256` active signing

- `EcdsaSigningKey.Algorithm` now defaults to `EcdsaSigningAlgorithm.ES384` (NIST P-384) instead of `ES256`, and `JwtSigningKeyConfigurationEntry.Algorithm` defaults to `"ES384"`.
- `EcdsaSigningAlgorithm.ES256` is now marked `[Obsolete]` because NIST deprecated ECDSA P-256 on December 30, 2026 (disallowed for signing starting January 1, 2028).
- Active `ES256` signing (`IsActiveSigningKey = true`) now fails closed at startup unless you explicitly opt in during transition with `AllowDeprecatedAlgorithmForSigning = true`.
- Retiring `ES256` verification keys (`IsActiveSigningKey = false` on the issuer or validation keys in resource APIs) continue to verify with **no opt-in required**.

Recommended migration path:

1. **Best (PQC-capable OS where `MLDsa.IsSupported` is `true`):** Rotate active signing to `MlDsaSigningKey` with `MLDsa65` (NIST recommended default) or `MLDsa87` (CNSA 2.0), keeping the retiring `ES256` public key with `IsActiveSigningKey = false` during the token-lifetime overlap window.
2. **Interim classical (OSes without FIPS 204 support):** Rotate active signing to `EcdsaSigningAlgorithm.ES384` (NIST P-384), `EcdsaSigningAlgorithm.ES512` (NIST P-521), or RSA >= 2048 bits (`PS256`/`PS384`/`PS512`/`RS256`/`RS384`/`RS512`; >= 3072-bit `PS384`/`RS384` for CNSA 1.0). All are NIST Acceptable through December 31, 2028.
3. **Zero asymmetric wire overhead:** Switch to `AccessTokenFormat.Opaque` with `TokenSecretHashAlgorithm.HmacSha256`/`384`/`512` or `HmacSha3_256`/`384`/`512`.
4. **Temporary transition opt-in (prior to January 1, 2028):** If you must continue issuing `ES256` tokens while migrating consumers, set `AllowDeprecatedAlgorithmForSigning = true` on the active `EcdsaSigningKey` (or `"AllowDeprecatedAlgorithmForSigning": true` in `appsettings.json`).

### 2. Verify ECDSA keys use NIST prime-field curves

`EcdsaSigningKey` now validates the exact NIST prime-field curve OID (`1.2.840.10045.3.1.7` for P-256, `1.3.132.0.34` for P-384, `1.3.132.0.35` for P-521) in addition to bit length. Non-NIST curves (such as `secp256k1` or Brainpool) are rejected. If you must use a non-NIST curve, supply a `CustomSigningKey`.

### 3. Optional: Upgrade TOTP authenticator hashing off HMAC-SHA1

NIST deprecated `HMAC-SHA1` generation through December 31, 2030 (disallowed from January 1, 2031). `IdentityJwtMfaOptions.AuthenticatorHashAlgorithm` remains `TotpHashAlgorithm.Sha1` by default for compatibility with consumer mobile authenticators that ignore the `otpauth://` `algorithm` parameter.

For enterprise or controlled authenticator clients that support RFC 6238 SHA-256 or SHA-512 (for example 1Password, Bitwarden, FreeOTP+, Aegis, KeePassXC):

```csharp
options.Mfa.AuthenticatorHashAlgorithm = TotpHashAlgorithm.Sha256; // or TotpHashAlgorithm.Sha512
```

> Note: Changing `AuthenticatorHashAlgorithm` affects verification of existing enrolled TOTP secrets. Plan re-enrollment when migrating users from SHA-1 to SHA-256 or SHA-512.

## Migrating from 5.x to 6.0.0

Version `6.0.0` is a major release introducing post-quantum ML-DSA JWT signing (FIPS 204 / RFC 9964), a crypto-agile polymorphic signing-key architecture with per-`kid` algorithm binding, configurable HMAC-SHA2/SHA3 token hashing, and optional store-backed opaque access tokens.

### 1. Replace `JwtSigningKeyDescriptor` and `JwtKeyAlgorithm`

`JwtSigningKeyDescriptor` and the closed `JwtKeyAlgorithm` enum have been replaced by an open polymorphic `JwtSigningKey` hierarchy:

| 5.x `JwtKeyAlgorithm` | 6.0.0 Key Type | 6.0.0 Algorithm Enum / Property |
| --- | --- | --- |
| `HS256`, `HS384`, `HS512` | `HmacSigningKey` | `HmacSigningAlgorithm.HS256` / `HS384` / `HS512` |
| `PS256`, `PS384`, `RS256` | `RsaSigningKey` | `RsaSigningAlgorithm.PS256` / `PS384` / `RS256` |
| `ES256`, `ES384` | `EcdsaSigningKey` | `EcdsaSigningAlgorithm.ES256` / `ES384` |
| *(new — post-quantum)* | `MlDsaSigningKey` | `MlDsaSigningAlgorithm.MLDsa44` / `MLDsa65` / `MLDsa87` |
| *(new — KMS/HSM/custom)* | `CustomSigningKey` | `Algorithm` string + `SecurityKey` / `KeyFactory` |

Before (5.x):

```csharp
options.SigningKeys.Add(new JwtSigningKeyDescriptor
{
    Kid = "signing-1",
    Algorithm = JwtKeyAlgorithm.ES256,
    Pem = privatePem,
    IsActiveSigningKey = true,
});
```

After (6.0.0):

```csharp
options.SigningKeys.Add(new EcdsaSigningKey
{
    Kid = "signing-1",
    Algorithm = EcdsaSigningAlgorithm.ES256,
    Pem = privatePem,
    IsActiveSigningKey = true,
});
```

If you bind `IdentityJwtOptions` or `IdentityJwtValidationOptions` from `IConfiguration` (`appsettings.json`), switch from raw `section.Bind(options)` to `options.BindFromConfiguration(section)` so polymorphic `SigningKeys` entries are materialized by their `"Algorithm"` value.

### 2. Custom `IJwtSigningCredentialsProvider` / `IJwtValidationKeysProvider`

- `IJwtValidationKeysProvider` now includes `ResolveValidationKeys(string? kid, string? algorithm)` for strict per-`kid` algorithm binding during mixed-algorithm rotation.
- When supplying custom signing/validation key providers (for example Azure Key Vault, AWS KMS, or HSM), set `options.UseCustomKeyProviders = true` and register your implementations via `AddSigningCredentialsProvider<T>()` / `AddValidationKeysProvider<T>()` so startup validation allows an empty `SigningKeys` list.

### 3. `PreviousTokenHashKeys` and `IJwtTokenGenerator`

- `PreviousTokenHashKeys` changed from `IDictionary<string, string>` to `IList<TokenHashKeyDescriptor>` so each retained historical key declares its `KeyId`, `Key`, and `Algorithm` (`TokenSecretHashAlgorithm`).
- New hashes emit algorithm-versioned key IDs (`<alg-prefix>:<keyId>`, e.g., `hmac-sha256:default` or `hmac-sha3-256:k2`). Legacy 5.x bare key IDs (`default`) remain verifiable without re-hashing existing rows.
- `IJwtTokenGenerator.GenerateAccessToken` is now asynchronous: `GenerateAccessTokenAsync(JwtTokenDescriptorContext, CancellationToken = default)`.

### 4. Apply database schema updates before deploying 6.0.0

- **SQL Server (required for all SQL Server JWT-store deployments, including JWT-only):**
  1. **Create `[IdentityJwtOpaqueAccessTokens]`:** Revocation, refresh replay cascade, and `JwtStoreCleanupHostedService` call `IOpaqueAccessTokenStore` unconditionally, so omitting this table causes missing-object errors even when issuing JWTs. Running the updated `db/SqlServer/IdentityJwt/IdentityJwt.sql` or `SqlServerJwtSchemaHelper.BuildCreateSchemaAndTablesSql(...)` creates any missing tables (they are create-only `IF OBJECT_ID(...) IS NULL` scripts).
  2. **Alter existing 5.x columns explicitly:** Create-only scripts do not modify already-existing tables. On existing databases, run explicit `ALTER TABLE` statements to widen `[TokenHash]`, `[ReplacedByTokenHash]`, and `[OtpCodeHash]` from `CHAR(64)` to `VARCHAR(128)` (dropping and recreating the clustered `IX_*_TokenHash` indexes on `IdentityJwtRefreshTokens` and `IdentityJwtMfaChallenges` around altering `[TokenHash]`) and `[HashKeyId]` from `NVARCHAR(64)` to `NVARCHAR(128)` to accommodate SHA-384/SHA-512/SHA3 digests and algorithm-versioned key IDs.
- **PostgreSQL / SQLite / MySQL / Oracle (required for all relational JWT-store deployments):** Run the updated `db/<Provider>/IdentityJwt.sql` (or `<Provider>JwtSchemaHelper.EnsureSchemaAndTablesAsync`) to add the `<prefix>_access` table, its indexes, and the `'access'` lock row. Existing hash columns already use `VARCHAR(64)` SHA-256 row keys and JSON `payload`, so no existing column resize is needed.

### 5. Adopting ML-DSA (post-quantum JWT signing)

- ML-DSA requires an OS cryptographic provider that supports FIPS 204 (`MLDsa.IsSupported == true`): Windows 11 / Windows Server 2025 with PQC CNG support, or Linux with OpenSSL 3.5+. Startup fails fast with an explicit message if an `MlDsaSigningKey` is configured on an unsupported host.
- Roll out without downtime:
  1. Deploy the new `MlDsaSigningKey` (public key) to all resource APIs alongside the active classical `EcdsaSigningKey`/`RsaSigningKey` (each with a distinct `Kid`).
  2. Switch `IsActiveSigningKey = true` to the `MlDsaSigningKey` on the issuer while retaining the classical verification key until all previously issued access tokens expire plus clock skew.
  3. Remove the retired classical key.
- Note that `ML-DSA-65` JWT signatures are ~4.4 KB Base64Url-encoded. Verify reverse-proxy header limits (`large_client_header_buffers`, Kestrel `MaxRequestHeadersTotalSize`, etc.), or switch to `AccessTokenFormat.Opaque` if header size is constrained.

## Migrating from 5.x to 5.2.0

If you are still on 4.x, review the [4.x to 5.0.0 changes](#migrating-from-4x-to-500) before following these steps.

### Upgrade and rebuild generated stores

1. Use the .NET 11 SDK (`11.0.100` or later) or another build host with Roslyn 5.12 or later. This is a build requirement, not a requirement to retarget your app. Generated code still requires C# 11 or later. The core runtime targets `netstandard2.0`, `net10.0`, and `net11.0`; the optional ASP.NET Core packages target `net10.0` and `net11.0`.
2. Upgrade `AdaskoTheBeAsT.Identity.Dapper` and your provider package to `5.2.0` together. Rebuild every project that generates stores and replace any checked-in generated code. Keep your existing Identity schema and type-handler initialization.
3. If you use Oracle parameters or type handlers in handwritten code, replace `Dapper.Oracle` references and imports with `AdaskoTheBeAsT.Dapper.Oracle` and rebuild. If you choose to switch MySQL drivers, remove the old generator before adding the other one and register the connection provider for the new driver. The MySQL schema scripts and generated `MySqlDapperConfig` are shared by both drivers.

### Adopt JWT and MFA only if needed

- Your existing Identity registration can stay as it is. To add the new endpoints or standalone resource API validation, follow [JWT and sessions](docs/jwt-and-sessions.md) and the [MFA guide](docs/mfa.md).
- For a shared database-backed deployment, choose one [JWT persistence provider](docs/jwt-persistence.md) and apply its separate migration before starting the app. These tables do not replace Identity tables or import existing sessions. With the default in-memory stores, a restart clears sessions and revocations.
- If you deploy the example Web API, update any custom wiring for the move to built-in dependency injection. The form-encoded `POST /api/token` still accepts password and refresh grants. For MFA accounts, handle HTTP 400 `mfa_required` and submit the returned challenge token through `POST /auth/login/mfa`, or switch to the JSON `/auth/*` flow. Plan for users to sign in again rather than carrying over refresh tokens from the old in-memory issuer. See the [HTTP contract](docs/auth-api.md).
- When replacing the new package's default in-memory stores with a distributed cache, supply a shared `IAtomicMfaChallengeCache` via `AddDistributedCacheStores<TUser, TMfaCache>()`. Refresh rotation also needs a shared refresh-token store across instances, or use a database provider for both.

### Adopt user profiles or private folders only if needed

Install the ASP.NET Core persistence package for your database (`Sqlite`, `PostgreSql`, `MySql`, `MySqlConnector`, `Oracle`, or `SqlServer`) and apply the [profile or folder migration](docs/user-data.md#providers-and-migrations) after the Identity user table exists. On SQLite, enable `Foreign Keys=True` on all connections writing to that database, including connections that delete users. Register each feature separately, resolve the owner from the authenticated local account, and supply a resolver for each type of folder shortcut. None of the provider packages add routes or put profile data into JWTs.

## Migrating from 4.x to 5.0.0

Version 5.0.0 changes generated SQL, concurrency behavior, and the example API. Do not mix old generated stores with the new runtime.

### 1. Upgrade and regenerate

- Upgrade `AdaskoTheBeAsT.Identity.Dapper` and your provider package to `5.0.0` together.
- Generated SQL requires C# 11 or later. The 5.0.0 shared runtime targets `netstandard2.0`.
- Rebuild every project containing generated stores, including libraries deployed with your application. Replace manually retained generated output.
- Install a compatible database driver in the consuming project; provider packages do not supply the driver. Keep provider type-handler initialization from the README.

### 2. Review database mappings

Eligible public read/write custom properties, including inherited properties, now participate in persistence. Add corresponding columns before deploying, or mark properties that must not be persisted with `[NotMapped]`. Review `[Column]` mappings on users, roles, and auxiliary entities.

SQL Server database-generated IDs use the ID column's default. GUID schemas can use `NEWSEQUENTIALID()`. String-key tables require a default or `[InsertOwnId]` with an application-supplied ID. `[InsertOwnId]` is inherited.

Concurrency fixes use existing Identity stamp and token-value columns; they do not require a new version column. Existing null concurrency stamps remain supported.

### 3. Stop assigning replacement concurrency stamps

Pass the stamp loaded from the database into `UpdateAsync` or `DeleteAsync`. Do not generate a replacement stamp before updating. The store rotates the stamp only after a successful update.

A stale or deleted user/role returns an `IdentityResult` containing `ConcurrencyFailure`. Reload the entity and reassess the requested change before retrying; do not blindly retry with stale data.

Token replacement uses an atomic value comparison and can throw `DBConcurrencyException` if another operation changes the token. Repeated writes of the same value are idempotent. Recovery-code redemption atomically consumes codes and prevents concurrent replay.

### 4. Update handwritten SQL and custom stores

Generated consumers receive these contracts automatically. Handwritten SQL implementations must implement:

| Interface | Required SQL behavior |
| --- | --- |
| `IIdentityUserConcurrencySql` | User updates and deletes compare the stored concurrency stamp |
| `IIdentityRoleConcurrencySql` | Role updates and deletes compare the stored concurrency stamp |
| `IIdentityUserTokenConcurrencySql` | `UpdateSql` compares the original token value before replacement |

User/role update SQL receives `OriginalConcurrencyStamp` for the comparison and `ConcurrencyStamp` for the new value. Delete SQL compares the supplied `ConcurrencyStamp`. Token update SQL receives `OriginalValue` for comparison and `Value` for replacement, along with `UserId`, `LoginProvider`, and `Name`.

Use null-safe, exact comparisons for stamps and token values rather than a database's case-insensitive or trailing-space-insensitive text comparison. Preserve database nulls during materialization; do not replace them with Identity constructor defaults.

Review custom protected overrides. Token replacement now uses `TryUpdateTokenImplAsync`, not a remove/add pair. Recovery-code redemption reads and conditionally updates tokens directly, so overriding only `GetTokenAsync` or `ReplaceCodesAsync` no longer customizes that path. Legacy SQL is rejected rather than used for unsafe writes.

Generator extension APIs also changed: `ISourceGeneratorHelper.GenerateCode` accepts the new three-element tuple, some Oracle helper methods require mapping/configuration arguments, and generated SQL no longer calls the old `GenerateUsing` hook. Recompile extensions against the new signatures.

#### Paging and claim batching

Generated user and role stores implement `IPagedUserStore<TUser>` and `IPagedRoleStore<TRole>`. Use `GetUsersPageAsync` / `GetRolesPageAsync` for database-side enumeration, with a nonnegative offset, a page size of 1–1000, and cancellation. Ordering uses the mapped ID column; paging is not a snapshot across concurrent changes. Large offsets can still require substantial database work.

The existing `Users` and `Roles` properties still materialize the full table. Applying LINQ `Where`, `Skip`, or `Take` to them does not move those operations into SQL. Migrate large-directory callers to the new methods. If injecting a paging interface directly, register it against the same scoped Identity store instance.

Handwritten SQL must implement `IIdentityUserPagingSql` / `IIdentityRolePagingSql` to support paging; otherwise the new methods throw regeneration guidance. The SQL receives `Offset` and `PageSize`.

Generated claim SQL implements `IIdentityUserClaimBatchSql`. Handwritten claim SQL can opt in with indexed statement templates, create-bind property names, and provider-specific prefix/suffix values, or keep the per-claim fallback. Templates are composite-format strings: `{0}` is the bind-name index, and literal braces must be doubled. Custom stores can override `CreateClaimBatchParameters` for provider-specific typed binding; custom claim factories remain in use.

Batches retain at most 32 claim entities and target at most 900 bind parameters, except when a single entity already exceeds that budget. They do not provide a new transaction spanning every batch. Do not assume failure or cancellation rolls back earlier statements or batches.

Null-aware query plans are cached per entity type, up to 64 distinct schemas. `SqlMapper.SetTypeMap` changes invalidate those plans. Configure maps and handlers at startup; this does not change Dapper's global null-assignment setting or bound its own caches.

### 5. Update example API configuration and clients

- The example retains a publicly known demo signing key and can run locally in `Development` without a key override. Startup rejects that key in every other environment, including `Production` and `Staging`.
- For a real deployment, override the demo key with a private, cryptographically random `TokenServiceOptions:SigningKey`, at least 32 UTF-8 bytes. The environment-variable name is `TokenServiceOptions__SigningKey`. Never commit a private signing key.
- Changing the signing key invalidates existing access tokens.
- Authenticate user administration requests. User-specific operations require the owner or an `Administrator`; role administration requires an `Administrator`.
- Provision the first administrator through a trusted process. Public registration cannot assign roles.
- JWT `sub` identifies the immutable user ID rather than the username.
- Refresh tokens are single-use and bound to user ID and security stamp. Replace a consumed refresh token with the newly returned token.
- Set `TokenServiceOptions:RefreshTokenCapacity` if the default of 10,000 outstanding tokens is unsuitable. The value must be positive and is captured at service construction. At capacity, issuance evicts the oldest outstanding token, requiring that client to sign in again. Expired/consumed tokens free slots; disposal clears the store.
- Code constructing `TokenService` directly must supply `(TokenServiceOptions, TimeProvider)` instead of an `IMemoryCache`. Register `TimeProvider.System` as a singleton or supply a test clock. The refresh model no longer has `ProtectedTicket`, `RefreshTokenId`, or `IssuedUtc`; no access-token JWT is retained.
- `GET /api/Role` defaults to `offset=0&pageSize=100`, with page sizes limited to 1–1000. Update clients that previously expected every role in one response.
- Invalid password forms return HTTP 400 with `invalid_request`. Unsupported grants, including `client_credentials`, return HTTP 400 with `unsupported_grant_type`.
### 6. Validate before deployment

Run your application's create/read/update/delete, claim, login, and token tests against its actual database schema. Include stale writes, null stamps, custom fields, and concurrent recovery-code redemption. Generator compilation coverage is not a guarantee for every key/schema/database combination.
