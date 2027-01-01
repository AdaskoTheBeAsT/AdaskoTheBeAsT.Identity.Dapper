# 🚀 AdaskoTheBeAsT.Identity.Dapper

[![License](https://img.shields.io/badge/license-Apache%202.0-blue.svg)](https://github.com/AdaskoTheBeAsT/AdaskoTheBeAsT.Identity.Dapper/blob/main/LICENSE)
[![NuGet](https://img.shields.io/nuget/v/AdaskoTheBeAsT.Identity.Dapper.svg)](https://www.nuget.org/packages/AdaskoTheBeAsT.Identity.Dapper/)
[![SDK](https://img.shields.io/badge/SDK-.NET%2011.0.100-512BD4.svg)](https://dotnet.microsoft.com/)
[![Target](https://img.shields.io/badge/target-netstandard2.0%20%7C%20net10.0%20%7C%20net11.0-7f52ff.svg)](https://dotnet.microsoft.com/)
[![Post-Quantum](https://img.shields.io/badge/post--quantum-ML--DSA%20FIPS%20204%20%7C%20HMAC--SHA3-0f766e.svg)](#-post-quantum-security)

> Compile-time ASP.NET Core Identity stores and **post-quantum-ready** Minimal API authentication for Dapper: NIST FIPS 204 / RFC 9964 **ML-DSA** JWT signing, quantum-safe **HMAC-SHA3** secret hashing, opaque reference access tokens, MFA, refresh rotation, and token revocation.
>
> If you like ASP.NET Core Identity but do not want EF Core in the store layer, this repository gives you source-generated Dapper stores and SQL for SQL Server, PostgreSQL, MySQL, Oracle, and SQLite, plus optional ASP.NET Core post-quantum JWT, opaque bearer token, and MFA packages built for single-service and distributed microservice APIs.

**Start here:** [Post-quantum security](#-post-quantum-security) · [Use the Identity stores](#-quick-start) · [Add JWT and MFA](#jwt-authentication-mfa-and-authorization) · [Store profiles and folders](#user-profiles-and-private-folders) · [Upgrade to 7.0.0](MIGRATION.md#migrating-from-6x-to-700)

## ✨ Why developers like it

- 🛡️ **Post-quantum security & NIST Dec 2026 alignment (`7.0.0`):** first-class **ML-DSA-44 / 65 / 87** (NIST FIPS 204 / IETF RFC 9964) JWT signing and verification, NIST-aligned `ES384`/`ES512`/`PS*`/`RS*` interim defaults with exact NIST prime-field curve OID enforcement and fail-closed deprecated `ES256` signing guardrails, zero-downtime classical-to-PQC key rotation with strict per-`kid` algorithm binding, opt-in RFC 9964 (`kty: "AKP"`) JWKS, **HMAC-SHA3** token secret hashing, configurable SHA-256/SHA-512 TOTP, and store-backed opaque access tokens
- ⚡ Fast runtime path powered by Dapper
- 🧠 Source-generated stores and provider-specific SQL instead of hand-written plumbing
- 🧩 Works with `string`, `int`, `long`, and `Guid` keys
- 🏗️ Supports custom Identity properties and custom column names
- 🗄️ Covers SQL Server, PostgreSQL, MySQL, Oracle, and SQLite
- 🎛️ Lets you skip normalized columns when you do not need them
- 🔐 Reusable ASP.NET Core Minimal API JWT & opaque access token issuance, post-quantum ML-DSA (FIPS 204 / RFC 9964) signing with per-`kid` algorithm binding, opt-in JWKS, configurable HMAC-SHA2/SHA3 secret hashing, TOTP/Email/SMS/Recovery-Code MFA, session-family refresh rotation, and `jti`/`sid`/`sub` revocation (`net10.0` & `net11.0`)
- 📁 Opt-in typed JSON user profiles (with optimistic concurrency and schema evolution) and private nested folders with access-checked entity shortcuts across all six database providers
- 🧪 Backed by provider-specific unit, TestHost, and database integration tests

## 🗄️ Supported providers

| Provider | NuGet package | Default schema | Extra startup step |
| --- | --- | --- | --- |
| SQL Server | `AdaskoTheBeAsT.Identity.Dapper.SqlServer` | `dbo` | none |
| PostgreSQL | `AdaskoTheBeAsT.Identity.Dapper.PostgreSql` | `public` | `PostgreSqlDapperConfig.ConfigureTypeHandlers();` |
| MySQL (`MySql.Data`) | `AdaskoTheBeAsT.Identity.Dapper.MySql` | n/a | `MySqlDapperConfig.ConfigureTypeHandlers();` |
| MySQL (`MySqlConnector`) | `AdaskoTheBeAsT.Identity.Dapper.MySqlConnector` | n/a | `MySqlDapperConfig.ConfigureTypeHandlers();` |
| Oracle | `AdaskoTheBeAsT.Identity.Dapper.Oracle` | empty by default | `OracleDapperConfig.ConfigureTypeHandlers();` |
| SQLite | `AdaskoTheBeAsT.Identity.Dapper.Sqlite` | n/a | `SQLitePCL.Batteries.Init();` and `SqliteDapperConfig.ConfigureTypeHandlers();` |

The shared runtime package is `AdaskoTheBeAsT.Identity.Dapper`; most applications install a provider package and let that pull in the core runtime.

Provider packages ship one `netstandard2.0` source generator for compiler hosts with Roslyn 5.12 or later. Build with the .NET 11 SDK even when targeting .NET 10. Consuming projects need C# 11 or later because the generated code uses raw string literals. NuGet selects the application's runtime assets separately from the shared library's `netstandard2.0`, `net10.0`, and `net11.0` builds.

## ⚡ Quick start

### 1. Install the provider package and its database driver

The provider package pulls in the shared runtime, Dapper, and Identity stores.
Install a compatible database driver where shown below. Both MySQL generator
packages include their respective drivers, and the Oracle provider brings in
`AdaskoTheBeAsT.Dapper.Oracle`.

```bash
# SQL Server
dotnet add package AdaskoTheBeAsT.Identity.Dapper.SqlServer
dotnet add package Microsoft.Data.SqlClient --version 8.0.0

# PostgreSQL
dotnet add package AdaskoTheBeAsT.Identity.Dapper.PostgreSql
dotnet add package Npgsql --version 11.0.0

# MySQL with MySql.Data (includes the driver)
dotnet add package AdaskoTheBeAsT.Identity.Dapper.MySql

# MySQL with MySqlConnector (alternative; includes the driver)
dotnet add package AdaskoTheBeAsT.Identity.Dapper.MySqlConnector

# Oracle
dotnet add package AdaskoTheBeAsT.Identity.Dapper.Oracle
dotnet add package Oracle.ManagedDataAccess.Core --version 23.26.401

# SQLite
dotnet add package AdaskoTheBeAsT.Identity.Dapper.Sqlite
dotnet add package Microsoft.Data.Sqlite.Core --version 10.0.16 # For .NET 10; use 11.0.1 on .NET 11
dotnet add package SQLitePCLRaw.bundle_e_sqlite3 --version 3.0.5
```

### 2. Define your Identity types

```csharp
using System.ComponentModel.DataAnnotations.Schema;
using AdaskoTheBeAsT.Identity.Dapper.Attributes;
using Microsoft.AspNetCore.Identity;

namespace MyApp.Identity;

public sealed class ApplicationRole : IdentityRole<Guid>
{
}

public sealed class ApplicationRoleClaim : IdentityRoleClaim<Guid>
{
}

[InsertOwnId]
public sealed class ApplicationUser : IdentityUser<Guid>
{
    [Column("IsActive")]
    public bool IsActive { get; set; }
}

public sealed class ApplicationUserClaim : IdentityUserClaim<Guid>
{
}

public sealed class ApplicationUserLogin : IdentityUserLogin<Guid>
{
}

public sealed class ApplicationUserRole : IdentityUserRole<Guid>
{
}

public sealed class ApplicationUserToken : IdentityUserToken<Guid>
{
}
```

`[InsertOwnId]` is optional and useful when you want to keep external identity IDs unchanged.
For MySQL-generated string or GUID IDs without `[InsertOwnId]`, enable `AllowUserVariables=true` in the connection string.

Choose only one MySQL generator package per consumer project. Both use the same `db/MySql` schema scripts and the generated `AdaskoTheBeAsT.Identity.Dapper.MySql.MySqlDapperConfig`. With MySqlConnector, implement and register `IIdentityDbConnectionProvider<MySqlConnector.MySqlConnection>` instead of the `MySql.Data` connection provider.

### 3. Add optional MSBuild settings

Provider packages already ship sensible defaults. Add overrides only when you need them:

```xml
<PropertyGroup>
  <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
  <CompilerGeneratedFilesOutputPath>Generated</CompilerGeneratedFilesOutputPath>
  <AdaskoTheBeAsTIdentityDapper_SkipNormalized>false</AdaskoTheBeAsTIdentityDapper_SkipNormalized>
  <AdaskoTheBeAsTIdentityDapper_DbSchema>dbo</AdaskoTheBeAsTIdentityDapper_DbSchema>
</PropertyGroup>
```

### 4. Register the connection provider and Identity stores

The example below uses SQL Server, but the pattern is the same for other providers.

```csharp
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

builder.Services.AddSingleton<IIdentityDbConnectionProvider<SqlConnection>, IdentityDbConnectionProvider>();

builder.Services.AddIdentity<ApplicationUser, ApplicationRole>()
    .AddUserStore<ApplicationUserStore>()
    .AddRoleStore<ApplicationRoleStore>()
    .AddDefaultTokenProviders();

public sealed class IdentityDbConnectionProvider : IIdentityDbConnectionProvider<SqlConnection>
{
    private readonly IConfiguration _configuration;

    public IdentityDbConnectionProvider(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public SqlConnection Provide() => new(_configuration.GetConnectionString("DefaultConnection")!);
}
```

`ApplicationUserStore`, `ApplicationUserOnlyStore`, and `ApplicationRoleStore` are generated during build.

### 5. Build once to generate the stores

```bash
dotnet build
```

If `EmitCompilerGeneratedFiles` is enabled, generated files are written to the folder configured by `CompilerGeneratedFilesOutputPath`.

### 6. Create the database schema

This library generates store code and SQL access logic, but it does not create your database schema for you.

Use the scripts in `db/`:

- `db/SqlServer/` contains SSDT-style `.sqlproj` schema projects plus SQL scripts for JWT and user-data stores
- `db/PostgreSQL/`, `db/MySql/`, `db/Oracle/`, and `db/SQLite/` contain SQL scripts for Identity, JWT, and user-data stores
- scripts are available for `string`, `int`, `bigint`, and `Guid` keys
- each provider includes normalized and `WithoutNormalized...` variants

## ⚙️ Configuration reference

| Property | Default | Applies to | What it changes |
| --- | --- | --- | --- |
| `EmitCompilerGeneratedFiles` | `false` | all providers | writes generated code to disk |
| `CompilerGeneratedFilesOutputPath` | `Generated` | all providers | changes the generated output folder |
| `AdaskoTheBeAsTIdentityDapper_SkipNormalized` | `false` | all providers | skips normalized role and user columns |
| `AdaskoTheBeAsTIdentityDapper_DbSchema` | `dbo` / `public` / empty | SQL Server, PostgreSQL, Oracle | changes the schema prefix used by generated SQL |
| `AdaskoTheBeAsTIdentityDapper_StoreBooleanAs` | `char` | Oracle only | stores booleans as `char`, `number`, or `string` |

### Provider notes

- PostgreSQL: call `PostgreSqlDapperConfig.ConfigureTypeHandlers();`
- MySQL: call `MySqlDapperConfig.ConfigureTypeHandlers();`
- Oracle: call `OracleDapperConfig.ConfigureTypeHandlers();`
- SQLite: call `SQLitePCL.Batteries.Init();` and `SqliteDapperConfig.ConfigureTypeHandlers();`

## Bounded reads and claim writes

Use `IPagedUserStore<TUser>.GetUsersPageAsync` and `IPagedRoleStore<TRole>.GetRolesPageAsync` for large directories. Generated stores implement both capabilities on their respective store types:

```csharp
var store = (IPagedUserStore<ApplicationUser>)serviceProvider
    .GetRequiredService<IUserStore<ApplicationUser>>();
var users = await store.GetUsersPageAsync(
    offset: 0, pageSize: 100, cancellationToken: cancellationToken);
```

Paging runs in the database, orders by the mapped ID column, accepts nonnegative offsets, and limits page sizes to 1–1000. Register the paging interfaces separately if you want to inject them directly. Large offsets can still be expensive, and concurrent changes can move rows between pages.

Identity's existing `Users` and `Roles` properties remain eager, in-memory `IQueryable` collections for compatibility. Calling `Where`, `Skip`, or `Take` on them does **not** limit the database query. Switch enumeration code to the explicit paging APIs to bound memory.

User claim additions and removals use batches of at most 32 claims, reduced as needed toward a 900-bind-parameter budget. The batches preserve custom claim factories and typed null parameters. Handwritten SQL without `IIdentityUserClaimBatchSql` keeps the per-claim path. Batching does not introduce an all-chunks transaction: earlier work may remain if a later statement fails or the operation is cancelled.

Null-aware materializers cache up to 64 schema plans per entity type and compile null setters once per plan. Changing a Dapper type map invalidates these plans. This bounds this library's plan cache, not Dapper's separate caches.

## 🛡️ Post-quantum security

Version `7.0.0` builds on `6.0.0`'s post-quantum foundation and aligns all enabled defaults, curve validation, and guardrails with the **December 30, 2026 NIST/USG post-quantum statement** and updated NIST Crypto Transitions Timelines ([ADR 0002](docs/adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md)).

| Capability | What it delivers | Standard / Details |
| --- | --- | --- |
| **Post-quantum JWT signing** | Native `ML-DSA-44`, `ML-DSA-65` (recommended default), and `ML-DSA-87` signing and verification via `MlDsaSigningKey` | NIST FIPS 204 · IETF RFC 9964 (`kty: "AKP"`) · .NET `MLDsa` |
| **Flexible PQC key formats** | Load ML-DSA keys from PKCS#8/SPKI PEM, 32-byte raw seed/public key bytes (or Base64Url), RFC 9964 JWK (`Jwk` / `JwkJson`), or X.509 certificates | Fail-fast startup check when OS lacks `MLDsa.IsSupported` |
| **Zero-downtime classical → PQC rotation** | Polymorphic `JwtSigningKey` hierarchy (`MlDsaSigningKey`, `EcdsaSigningKey`, `RsaSigningKey`, `HmacSigningKey`, `CustomSigningKey`) with strict per-`kid` algorithm binding | Blocks algorithm confusion & downgrade across mixed key sets |
| **Opt-in PQC & classical JWKS** | Programmatic `IJwtJwksProvider` and opt-in `/.well-known/jwks.json` endpoint exporting public `AKP`, `EC`, and `RSA` keys (never private or `HS*` keys) | Filterable via `JwksKeyFilter`: `All`, `ClassicalOnly`, `PostQuantumOnly` |
| **Quantum-safe token secret hashing** | Configurable `HMAC-SHA3-256` / `384` / `512` and `HMAC-SHA2-256` / `384` / `512` for refresh tokens, opaque access tokens, MFA challenges, and OTPs | Algorithm-versioned key IDs (`<alg>:<kid>`) + zero-downtime `PreviousTokenHashKeys` rotation + configurable `OpaqueTokenByteCount` |
| **Opaque (reference) bearer tokens** | Store-backed opaque access tokens (`AccessTokenFormat.Opaque`) and mixed-mode validation (`JwtOrOpaque` / `OpaqueOnly`) | Zero asymmetric crypto on the HTTP wire, instant revocation, and compact headers when ~4.4 KB ML-DSA JWT signatures exceed proxy budgets |

### Quick example: ML-DSA-65 issuer + HMAC-SHA3-256 + JWKS

```csharp
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Endpoints;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

builder.Services.AddIdentityJwtApi<ApplicationUser>(options =>
{
    options.Issuer = "https://auth.example.com";
    options.Audiences.Add("https://api.example.com");

    // Quantum-resistant symmetric hashing for stored refresh/opaque/MFA secrets
    options.TokenHashAlgorithm = TokenSecretHashAlgorithm.HmacSha3_256;
    options.TokenHashKeyId = "k2";
    options.TokenHashKey = builder.Configuration["Auth:TokenHashKey"];

    // Active post-quantum ML-DSA-65 signing key (supports PEM, 32-byte seed, RFC 9964 JWK, or X.509 cert)
    options.SigningKeys.Add(new MlDsaSigningKey
    {
        Kid = "pqc-2026-01",
        Algorithm = MlDsaSigningAlgorithm.MLDsa65,
        PrivateSeedBase64Url = builder.Configuration["Auth:MlDsa65SeedBase64Url"],
        IsActiveSigningKey = true,
    });

    // Optional: keep a retiring classical key during rolling cutover (strictly bound to its kid + alg)
    options.SigningKeys.Add(new EcdsaSigningKey
    {
        Kid = "es384-2026",
        Algorithm = EcdsaSigningAlgorithm.ES384,
        Pem = builder.Configuration["Auth:RetiringEs384PublicPem"],
        IsActiveSigningKey = false,
    });
});

// Expose opt-in RFC 9964 + classical JWKS alongside the auth endpoints:
app.MapGroup("/api/auth").MapIdentityJwtApi<ApplicationUser>(endpoints =>
{
    endpoints.EnableJwksEndpoint = true;
    endpoints.JwksKeyFilter = JwksKeyFilter.All; // or PostQuantumOnly / ClassicalOnly
});
```

- **Host requirements for ML-DSA:** requires an OS cryptographic provider where `System.Security.Cryptography.MLDsa.IsSupported` is `true` (Windows 11 / Windows Server 2025 with PQC CNG support, or Linux with OpenSSL 3.5+). Startup fails fast with a clear diagnostic if ML-DSA is configured on an unsupported host.
- **Need custom KMS/HSM or experimental hybrid algorithms?** Supply `CustomSigningKey` or register your own `IJwtSigningCredentialsProvider` / `IJwtValidationKeysProvider` (`UseCustomKeyProviders = true`).
- **Deep dives:** [Post-quantum ML-DSA & rotation guide](docs/jwt-and-sessions.md#post-quantum-ml-dsa-signing-fips-204--rfc-9964) · [Quantum-safe hashing & opaque access tokens](docs/jwt-and-sessions.md#quantum-safe-token-hashing-and-entropy) · [ADR 0002: NIST Dec 2026 PQC alignment](docs/adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md) · [ADR 0001: Why Composite ML-DSA & SLH-DSA are deferred](docs/adr/0001-defer-composite-mldsa-and-slh-dsa.md)

## JWT authentication, MFA, and authorization

Install `AdaskoTheBeAsT.Identity.Dapper.AspNetCore` (.NET 10 or .NET 11) to add a JWT issuer to any ASP.NET Core Identity store, or to validate tokens in a separate API without hosting Identity.

| Feature | What you get | Guide |
| --- | --- | --- |
| JWT sign-in and sessions | Minimal API endpoints, rotating single-use refresh tokens, and logout for a token, session, or user | [JWT and sessions](docs/jwt-and-sessions.md) |
| Post-quantum ML-DSA & JWKS | `ML-DSA-44` / `65` / `87` (FIPS 204 / RFC 9964), NIST-aligned `ES384`/`ES512`/`PS*`/`RS*` interim defaults, polymorphic `JwtSigningKey` rotation with per-`kid` algorithm binding, custom providers, and opt-in JWKS | [ML-DSA & JWKS](docs/jwt-and-sessions.md#post-quantum-ml-dsa-signing-fips-204--rfc-9964) · [ADR 0002](docs/adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md) · [ADR 0001](docs/adr/0001-defer-composite-mldsa-and-slh-dsa.md) |
| Opaque tokens & secret hashing | Store-backed opaque (reference) bearer access tokens (`Jwt`, `Opaque`, `JwtOrOpaque`), configurable HMAC-SHA2/SHA3 token hashing, and configurable opaque entropy | [Opaque access tokens](docs/jwt-and-sessions.md#opaque-reference-access-tokens) |
| Multi-factor authentication | Authenticator TOTP, optional QR SVGs, email/SMS OTP, recovery codes, and one-time setup links | [MFA](docs/mfa.md) |
| Step-up authorization | Require a validated token with MFA assurance for sensitive endpoints | [MFA policies](docs/mfa.md#require-mfa-for-a-sensitive-api-operation) |
| Resource APIs | Validate issuer tokens using public keys and a shared revocation store | [Resource API setup](docs/jwt-and-sessions.md#validate-in-a-separate-resource-api) |
| Claim catalogs | Keep frontend hints in tokens and add API permissions and data scopes on the server | [Claim catalogs](docs/claim-catalog.md) |
| JWT persistence | Shared database state (refresh, MFA, revocation, and opaque access tokens) for SQL Server, PostgreSQL, SQLite, Oracle, and both MySQL drivers | [Packages, schemas, and registration](docs/jwt-persistence.md) |

For payloads and error responses, see the [HTTP endpoint reference](docs/auth-api.md). For browser token storage, refresh races, and redirects, see [browser integration](docs/browser-integration.md).

## User profiles and private folders

All six ASP.NET Core persistence packages include two independent, opt-in stores: `IUserProfileStore<TKey, TProfile>` for versioned JSON profiles with optimistic concurrency, and `IUserFolderStore<TKey>` for private nested folders with access-checked shortcuts to app entities. Neither feature changes the Identity store, adds JWT claims, or maps HTTP endpoints.

| Provider | NuGet package | Registration methods | Schema helper |
| --- | --- | --- | --- |
| SQL Server | `AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer` | `AddSqlServerUserProfiles`, `AddSqlServerUserFolders` | `SqlServerUserDataSchema` |
| PostgreSQL | `AdaskoTheBeAsT.Identity.Dapper.AspNetCore.PostgreSql` | `AddPostgreSqlUserProfiles`, `AddPostgreSqlUserFolders` | `PostgreSqlUserDataSchema` |
| MySQL (`MySql.Data`) | `AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySql` | `AddMySqlUserProfiles`, `AddMySqlUserFolders` | `MySqlUserDataSchema` |
| MySQL (`MySqlConnector`) | `AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySqlConnector` | `AddMySqlConnectorUserProfiles`, `AddMySqlConnectorUserFolders` | `MySqlConnectorUserDataSchema` |
| Oracle | `AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Oracle` | `AddOracleUserProfiles`, `AddOracleUserFolders` | `OracleUserDataSchema` |
| SQLite | `AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite` | `AddSqliteUserProfiles`, `AddSqliteUserFolders` | `SqliteUserDataSchema` |

Each provider package bundles `IdentityUserProfiles.sql` and `IdentityUserFolders.sql` under `sql/` (default `Guid` keys) and supports `Guid`, `string`, `int`, and `long` keys via `UserDataKeyType` plus custom schema/table/column overrides via `UserDataStoreOptions`.

```csharp
// Apply schema during deployment (or run the provider's SQL scripts under db/):
await PostgreSqlUserDataSchema.ApplyProfilesAsync<Guid>(connection);
await PostgreSqlUserDataSchema.ApplyFoldersAsync<Guid>(connection);

// Register stores using your existing IIdentityDbConnectionProvider<TConnection>:
builder.Services.AddPostgreSqlUserProfiles<Guid, AppProfile>(
    profile => !string.IsNullOrWhiteSpace(profile.DisplayName));
builder.Services.AddPostgreSqlUserFolders<Guid>();
builder.Services.AddScoped<IFolderEntityResolver<Guid>, ProjectFolderResolver>();
```

See [user profiles and private folders](docs/user-data.md) for migration scripts, database-specific notes (native JSON storage on every engine, foreign keys, cascading user deletes, per-owner serialization, and case-sensitive shortcuts), and access checks.

## Run the Angular or React sample

The [sample walkthrough](samples/JwtSpa/README.md) starts a real ASP.NET Core issuer with generated Identity stores and in-memory SQLite. Try registration, password sign-in, QR-based authenticator setup, recovery-code sign-in, MFA-only endpoints, refresh rotation, and session revocation without Docker or a database server.

- **[Angular](docs/angular-jwt-mfa-recipe.md):** standalone component, signals, and template-driven forms.
- **[React](docs/react-jwt-mfa-recipe.md):** Vite, TypeScript, controlled forms, and `useSyncExternalStore`.

## 📚 Examples and useful docs

- [Developer guides](docs/README.md): JWT, MFA, HTTP contracts, claims, user data, provider configuration, and browser integration
- [Angular and React samples](samples/JwtSpa/README.md): both run against the same local SQLite API
- [`samples/Sample.SqlServer2`](https://github.com/AdaskoTheBeAsT/AdaskoTheBeAsT.Identity.Dapper/tree/main/samples/Sample.SqlServer2) — SQL Server sample that consumes the NuGet packages
- [`samples/Sample.SqlServer`](https://github.com/AdaskoTheBeAsT/AdaskoTheBeAsT.Identity.Dapper/tree/main/samples/Sample.SqlServer) — SQL Server sample that references local projects
- [`src/AdaskoTheBeAsT.Identity.Dapper.WebApi`](https://github.com/AdaskoTheBeAsT/AdaskoTheBeAsT.Identity.Dapper/tree/main/src/AdaskoTheBeAsT.Identity.Dapper.WebApi) — runnable Web API example
- [`samples/OracleConsoleApp/PrepareOracleDb.txt`](https://github.com/AdaskoTheBeAsT/AdaskoTheBeAsT.Identity.Dapper/blob/main/samples/OracleConsoleApp/PrepareOracleDb.txt) — Oracle prep notes
- [`db/`](https://github.com/AdaskoTheBeAsT/AdaskoTheBeAsT.Identity.Dapper/tree/main/db) — provider schema scripts and SQL Server schema projects

## Upgrading to 7.0.0

Upgrade the core runtime, provider packages, and ASP.NET Core JWT packages together and rebuild to regenerate the stores. No database schema changes are required when upgrading from `6.0.0` to `7.0.0`. Applications using `AdaskoTheBeAsT.Identity.Dapper.AspNetCore` have breaking cryptographic defaults and guardrails: `EcdsaSigningKey.Algorithm` and `JwtSigningKeyConfigurationEntry.Algorithm` now default to `ES384`, `EcdsaSigningAlgorithm.ES256` is marked `[Obsolete]` and fails closed for active signing unless `AllowDeprecatedAlgorithmForSigning = true` is explicitly set (retiring verification keys continue working without opt-in), and `EcdsaSigningKey` now enforces exact NIST prime-field curve OIDs. Review the [7.0.0 migration guide](MIGRATION.md#migrating-from-6x-to-700), the [6.0.0 migration guide](MIGRATION.md#migrating-from-5x-to-600), the [5.2.0 migration steps](MIGRATION.md#migrating-from-5x-to-520), or the [4.x migration](MIGRATION.md#migrating-from-4x-to-500). See the [changelog](CHANGELOG.md) for full release details.

### Example API notes and limitations

`AdaskoTheBeAsT.Identity.Dapper.WebApi` uses built-in `Microsoft.Extensions.DependencyInjection` and `AdaskoTheBeAsT.Identity.Dapper.AspNetCore`. It mounts the JSON JWT and MFA endpoints at `/auth/*` and retains the legacy form-encoded `POST /api/token` endpoint (`grant_type=password` and `grant_type=refresh_token`).

The Web API includes a fixed, publicly known demo signing key, so no key override is required to run the example in `Development`. The application rejects that key in every other environment, including `Production` and `Staging`: anyone with the source can forge tokens using it. Outside `Development`, override `TokenServiceOptions:SigningKey` using a secret manager, user secrets, or the `TokenServiceOptions__SigningKey` environment variable. Use a private, cryptographically random value, not a password, and never commit it. The application also rejects missing, whitespace-only, or shorter-than-32-byte UTF-8 values.

To optionally override the demo key with a temporary development key in PowerShell:

```powershell
$env:TokenServiceOptions__SigningKey = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
dotnet run --project src/AdaskoTheBeAsT.Identity.Dapper.WebApi/AdaskoTheBeAsT.Identity.Dapper.WebApi.csproj -f net11.0
```

Changing the signing key invalidates existing access tokens. Provision the first `Administrator` through a trusted administrative process; public registration cannot grant that role.

By default, the Web API sample uses the in-memory refresh, MFA challenge, and revocation stores (`TokenServiceOptions:RefreshTokenCapacity` defaults to 10,000 outstanding tokens and must be positive). Restarting the process clears in-memory sessions and revocations; multi-instance deployments should wire `.AddSqlServerJwtStores(...)` (or another shared atomic store) and asymmetric signing keys.

`GET /api/Role` returns a database page, not the entire directory. It defaults to `offset=0&pageSize=100`; page size must be 1–1000. Clients must request subsequent pages to enumerate all roles.

Password sign-in applies Identity's eligibility and lockout checks. When two-factor authentication is enabled on an account, `/auth/login` returns `{ twoFactorRequired: true, mfaChallengeToken, defaultMethod, availableMethods }` and the legacy `POST /api/token` password grant returns HTTP 400 with `error = "mfa_required"` and `mfa_challenge_token` so clients can complete verification via `POST /auth/login/mfa`. Public registration cannot assign roles; omitted roles in an update leave membership unchanged.

Legacy `/api/token` requests use form data. Invalid password fields return HTTP 400 with `invalid_request`; unsupported grants, including `client_credentials`, return HTTP 400 with `unsupported_grant_type`.

### Tested configurations

Generator tests compile `string`, `int`, `long`, and GUID keys, both normalized-column modes, application-supplied IDs, inheritance, and custom mappings. Database integration suites execute a key/normalized-column/application-ID configuration matrix across all five providers, including mapped paging and nullable/excluded custom claim fields. Store contract tests cover stale writes, null stamps, exact token comparison, cancellation, and recovery-code races. Oracle additionally exercises inherited dates and custom auxiliary fields. This coverage is not an all-schema database compatibility guarantee.

## 🛠️ Local development

### Prerequisites

- .NET 11 SDK (`11.0.100` or later), plus the .NET 10 targeting pack and runtime for `net10.0` checks. `global.json` selects the test runner, not an SDK version.
- Docker Desktop / Docker Engine (or Windows SQL Server LocalDB for SQL Server JWT and user-data store integration tests)
- PowerShell 7+ for `clean.ps1` and `eng/package-smoke.ps1`
- Visual Studio + SSDT if you need to edit SQL Server `.sqlproj` database projects

### String templates

For multiline SQL and source templates, use raw strings (`"""`) and keep the closing delimiter aligned with the content indentation that should be removed. Use `$$"""` for interpolated C# templates: single braces remain literal, and `{{expression}}` inserts a value. If a template contains `"""`, use at least four quotes for its outer delimiter (`$$""""` when interpolating). Simple strings and newline separators can remain ordinary literals.

Generated SQL goes through the shared `RawStringLiteral.Format` helper, which chooses a delimiter longer than any embedded quote sequence and preserves SQL whitespace. Provider SQL builders should return SQL directly, without escaping quotes for C#.

Format SQL clauses on separate lines. Use leading commas for column lists and assignments, aligned just before the first item. Put `INNER JOIN` at the end of the preceding table line and indent the joined table under the first table. Put additional filter predicates on separate `AND` lines.

Place the opening delimiter on the line after `=` in generated SQL properties, with SQL content and the closing delimiter aligned:

```csharp
public string CreateSql { get; } =
    """
    INSERT INTO AspNetRoles([Name])
    OUTPUT inserted.[Id]
    VALUES(@Name);
    """;
```

### Handy commands

Tests use Microsoft.Testing.Platform, selected in `global.json`. Use `--project` and `--report-xunit-trx` rather than VSTest's positional project and `--logger` arguments. Reqnroll code-behind is generated under `obj`; switching framework plugins invalidates its generation cache. Tracked code-behind files remain untouched.

Use AwesomeAssertions for test assertions. xUnit remains the test runner, Reqnroll supplies scenarios, and Verify handles snapshots. Preserve exact exception types with `ThrowExactly` / `ThrowExactlyAsync` and ordered collection comparisons with `Equal` when order is part of the contract.

```bash
# restore everything
dotnet restore AdaskoTheBeAsT.Identity.Dapper.slnx

# build full solution (including SSDT .sqlproj dacpacs)
dotnet build AdaskoTheBeAsT.Identity.Dapper.slnx

# recommended filtered build loop (skips SSDT .sqlproj)
dotnet build WithoutSqlDb.slnf

# focused MySQL loop
dotnet build MySQL.slnf

# run the Web API sample (use -f net10.0 to run on .NET 10)
dotnet run --project src/AdaskoTheBeAsT.Identity.Dapper.WebApi/AdaskoTheBeAsT.Identity.Dapper.WebApi.csproj -f net11.0

# run the ASP.NET Core JWT + MFA unit & TestHost suite
dotnet test --project test/unit/AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test/AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.csproj

# run a provider unit snapshot test project
dotnet test --project test/unit/AdaskoTheBeAsT.Identity.Dapper.PostgreSql.Test/AdaskoTheBeAsT.Identity.Dapper.PostgreSql.Test.csproj

# run a provider integration test project (Docker required)
dotnet test --project test/integ/AdaskoTheBeAsT.Identity.Dapper.Sqlite.IntegrationTest/AdaskoTheBeAsT.Identity.Dapper.Sqlite.IntegrationTest.csproj

# pack all NuGet packages and run clean external consumer smoke checks on both runtimes
pwsh ./eng/package-smoke.ps1

# clean bin/obj folders
pwsh ./clean.ps1
```

The relational integration project runs the SQLite JWT and user-data tests and verifies JWT and user-data migration scripts by default. Set `IDENTITY_JWT_TEST_CONTAINERS=1` with a Linux Docker engine to also run PostgreSQL, Oracle, and both MySQL driver JWT and user-data integration tests:

```bash
IDENTITY_JWT_TEST_CONTAINERS=1 dotnet test --project test/integ/AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational.IntegrationTest/AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational.IntegrationTest.csproj

# SQL Server JWT and user-data integration tests (uses Docker or LocalDB)
dotnet test --project test/integ/AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.IntegrationTest/AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.IntegrationTest.csproj
```

## 🧭 Repository map

```text
src/
  AdaskoTheBeAsT.Identity.Dapper/                           shared runtime abstractions and base store types
  AdaskoTheBeAsT.Identity.Dapper.SqlServer/                 SQL Server source generator package
  AdaskoTheBeAsT.Identity.Dapper.PostgreSql/                PostgreSQL source generator package
  AdaskoTheBeAsT.Identity.Dapper.MySql/                     MySQL generator for MySql.Data
  AdaskoTheBeAsT.Identity.Dapper.MySqlConnector/            MySQL generator for MySqlConnector
  AdaskoTheBeAsT.Identity.Dapper.Oracle/                    Oracle source generator package
  AdaskoTheBeAsT.Identity.Dapper.Sqlite/                    SQLite source generator package
  AdaskoTheBeAsT.Identity.Dapper.AspNetCore/                ASP.NET Core Minimal API JWT, MFA, refresh, revocation & user-data abstractions
  AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer/      SQL Server JWT persistence, user profiles, and private folders
  AdaskoTheBeAsT.Identity.Dapper.AspNetCore.PostgreSql/     PostgreSQL JWT persistence, user profiles, and private folders
  AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySql/          MySQL (MySql.Data) JWT persistence, user profiles, and private folders
  AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySqlConnector/ MySQL (MySqlConnector) JWT persistence, user profiles, and private folders
  AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Oracle/         Oracle JWT persistence, user profiles, and private folders
  AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite/         SQLite JWT persistence, user profiles, and private folders
  AdaskoTheBeAsT.Identity.Dapper.WebApi/                    runnable example app

db/        schema scripts and SQL Server schema projects (including db/SqlServer/IdentityJwt)
eng/       packaging and external NuGet consumer smoke test scripts
samples/   consumer samples, including the Angular and React JWT playground
docs/      guides for JWT, MFA, persistence, claims, and browser integration
test/      unit, TestHost, API, and database integration test suites
```

## 🤝 Contributing

Pull requests are welcome. A good contributor loop is:

1. build the relevant solution filter (`WithoutSqlDb.slnf` or `MySQL.slnf`)
2. run the provider test project you touched
3. keep generated SQL and snapshots aligned with the implementation

## 📄 License

This project is licensed under the [Apache License 2.0](https://github.com/AdaskoTheBeAsT/AdaskoTheBeAsT.Identity.Dapper/blob/main/LICENSE).

## 💬 Support

- Issues: <https://github.com/AdaskoTheBeAsT/AdaskoTheBeAsT.Identity.Dapper/issues>
- NuGet: <https://www.nuget.org/packages/AdaskoTheBeAsT.Identity.Dapper/>

If this library saves you time, a GitHub star is always appreciated.
