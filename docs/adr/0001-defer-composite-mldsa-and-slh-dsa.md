# ADR 0001: Defer Composite ML-DSA and SLH-DSA JWT Signing

- **Status:** Accepted
- **Date:** 2026-04-20
- **Target Release:** 6.0.0

## Context

Version `6.0.0` introduces post-quantum cryptographic support in `AdaskoTheBeAsT.Identity.Dapper.AspNetCore`:

1. First-class **ML-DSA** (`ML-DSA-44`, `ML-DSA-65`, `ML-DSA-87`) JWT signing and verification per NIST FIPS 204 and IETF RFC 9964 (`kty: "AKP"`), built on .NET 10 `System.Security.Cryptography.MLDsa` and `Microsoft.IdentityModel.*` 8.25.0+.
2. A crypto-agile polymorphic `JwtSigningKey` hierarchy (`MlDsaSigningKey`, `EcdsaSigningKey`, `RsaSigningKey`, `HmacSigningKey`, `CustomSigningKey`), per-`kid` algorithm binding during mixed-algorithm rolling rotation, pluggable `IJwtSigningCredentialsProvider` / `IJwtValidationKeysProvider`, and an opt-in JWKS provider/endpoint.
3. Quantum-resistant symmetric hashing (`HMACSHA256`/`384`/`512` and `HMACSHA3_256`/`384`/`512` with algorithm-versioned key IDs), configurable opaque token entropy, and store-backed opaque (reference) access tokens.

During design, we also evaluated two additional post-quantum signature options:

- **Composite / Hybrid ML-DSA + Classical signatures** (e.g., ML-DSA-65 + ECDSA P-256 / Ed25519 / RSA, IETF LAMPS `draft-ietf-lamps-pq-composite-sigs`).
- **SLH-DSA** (Stateless Hash-Based Digital Signature Algorithm, NIST FIPS 205).

## Decision

We **defer** first-class implementations of Composite ML-DSA and SLH-DSA from `6.0.0`, while ensuring the `6.0.0` signing and validation abstractions require **no breaking changes** when either family is added in a future minor (`6.x`) release.

## Rationale

### 1. Composite / Hybrid ML-DSA Signatures

- **Unfinalized JOSE/JWT standardization:** While LAMPS composite signatures are progressing for X.509/CMS, there is no finalized IETF JOSE RFC assigning wire-stable JWT `alg` identifiers or JWK key representations for hybrid composite signatures.
- **No native .NET or IdentityModel support:** Neither .NET 10 BCL (`System.Security.Cryptography`) nor `Microsoft.IdentityModel.Tokens` 8.25.0 ships built-in composite `SecurityKey` / `ICryptoProvider` primitives. Shipping a proprietary `alg` format in `6.0.0` would risk interoperability lock-in and force a breaking change once the IETF JOSE specification stabilizes.
- **Low practical urgency for short-lived JWTs:** Unlike long-lived encrypted archives (which face Harvest-Now-Decrypt-Later attacks), bearer access tokens are short-lived authentication artifacts whose forgery requires real-time key compromise. Rolling migration from `ES256`/`RS256` to pure `ML-DSA-65` (with per-`kid` algorithm binding) or using store-backed opaque access tokens already addresses realistic transition risks today.

### 2. SLH-DSA (FIPS 205)

- **Signature size vs. HTTP header budgets:** SLH-DSA signatures range from ~7.8 KB (`SLH-DSA-128s`) to ~49.8 KB (`SLH-DSA-256f`) before Base64Url encoding (~10.5 KB to ~66 KB in an `Authorization: Bearer ...` header). Common reverse proxies, CDNs, and HTTP servers enforce default header limits of 8 KB–16 KB (Nginx `large_client_header_buffers`, IIS, Kestrel, Azure Front Door, Envoy), causing bearer JWT requests to fail with `431 Request Header Fields Too Large`.
- **Signing latency:** SLH-DSA signing is orders of magnitude slower than ML-DSA (tens to hundreds of milliseconds for `-s` parameter sets), making it poorly suited to high-throughput token issuance endpoints.
- **Missing JOSE/IdentityModel wire support:** `Microsoft.IdentityModel.Tokens` 8.25.0 does not yet provide `SlhDsaSecurityKey` or RFC-standardized JOSE `alg` bindings for SLH-DSA.
- **Better fit for SLH-DSA:** SLH-DSA is well suited to offline root certificates, firmware/artifact signing, and long-lived trust anchors, not per-request HTTP bearer JWTs.

## How 6.0.0 Prepares for Future 6.x Additions

The `6.0.0` architecture explicitly supports adding Composite ML-DSA, SLH-DSA, or hardware/KMS-backed algorithms without breaking existing callers:

1. **Open polymorphic `JwtSigningKey` hierarchy:** Future releases can introduce new subclasses (for example, `CompositeMlDsaSigningKey` or `SlhDsaSigningKey`) implementing `JwtSigningKey.Materialize(bool requirePrivateKey)` and `AlgorithmName`.
2. **Immediate escape hatch via `CustomSigningKey`:** Consumers who require experimental composite signatures, HSM/KMS remote signing, or custom `ICryptoProvider` implementations today can plug in `CustomSigningKey` (or register custom `IJwtSigningCredentialsProvider` / `IJwtValidationKeysProvider` implementations with `UseCustomKeyProviders = true`).
3. **String-based `AlgorithmName` and per-`kid` binding:** `DefaultJwtValidationKeysProvider` and `JwtBearerValidationPostConfigureOptions` bind `kid` to JOSE `alg` strings rather than a closed enum, so any future algorithm automatically participates in strict per-`kid` algorithm enforcement and mixed-algorithm rotation.
4. **Opaque access token alternative:** Deployments that require zero asymmetric cryptography on the HTTP bearer wire (or strict proxy header size budgets) can switch to `AccessTokenFormat.Opaque` immediately.

## Revisit Criteria

Revisit this ADR and implement first-class support in a future minor release (`7.x+`) when:

- IETF JOSE publishes a stable RFC assigning `alg` and JWK representations for Composite ML-DSA or SLH-DSA; **and**
- .NET (`System.Security.Cryptography`) and `Microsoft.IdentityModel.Tokens` ship GA `SecurityKey` / `ICryptoProvider` support for those algorithms.

> **December 30, 2026 Review Note:** Reaffirmed in [ADR 0002](0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md) following the December 30, 2026 NIST/USG post-quantum statement and updated Crypto Transitions Timelines. Neither Composite ML-DSA (`draft-ietf-jose-pq-composite-sigs`) nor SLH-DSA (`draft-ietf-cose-sphincs-plus`) has a finalized IETF JOSE RFC or GA .NET / `Microsoft.IdentityModel.Tokens` JWT primitive yet, so this deferral remains in effect for `7.0.0`.

## Consequences

- `6.0.0` avoids premature, non-standard JOSE wire formats and HTTP 431 header failures.
- Adding Composite ML-DSA or SLH-DSA in `6.x` will be purely additive.
- Organizations with immediate hybrid or KMS requirements can integrate via `CustomSigningKey` or custom key providers without waiting for a library release.
