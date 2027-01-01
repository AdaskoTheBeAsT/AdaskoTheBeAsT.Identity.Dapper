# ADR 0002: Align Enabled Cryptographic Algorithms with NIST December 2026 Post-Quantum Timelines

- **Status:** Accepted
- **Date:** 2026-12-30
- **Target Release:** 7.0.0
- **Related:** [ADR 0001: Defer Composite ML-DSA and SLH-DSA JWT Signing](0001-defer-composite-mldsa-and-slh-dsa.md)

## Context

On December 2, 2026, ONCD, NSA, and CISA issued a joint statement and NSA Cybersecurity Advisory PP-26-4956 urging immediate acceleration toward post-quantum cryptography (PQC). On December 30, 2026, NIST published its follow-up USG statement ([USG Follow-Up Joint Statement on Post-Quantum Cryptography](https://www.nist.gov/news-events/news/2026/12/usg-follow-joint-statement-post-quantum-cryptography)), announced accelerated transition timelines ([Accelerating Cryptographic Algorithm Transition](https://csrc.nist.gov/News/2026/accelerating-cryptographic-algorithm-transition)), and published the machine-readable [NIST Crypto Transitions Timelines](https://csrc.nist.gov/projects/crypto-transitions/timelines) catalog (`crypto-status.json` v0.1.0, superseding SP 800-131A and NIST IR 8547).

The updated NIST transition schedule establishes the following algorithm statuses relevant to `AdaskoTheBeAsT.Identity.Dapper.AspNetCore`:

| Algorithm Family | NIST Status (Dec 30, 2026) | Deprecation / Disallowance Milestones | Notes |
| --- | --- | --- | --- |
| **ML-DSA** (`ML-DSA-44`, `ML-DSA-65`, `ML-DSA-87`, FIPS 204) | **Acceptable** | Acceptable across all periods | `ML-DSA-65` is NIST's recommended default; `ML-DSA-87` satisfies CNSA 2.0. |
| **ECDSA P-256 (`ES256`) & curves < 384 bits** | **Deprecated now** | Deprecated through **Dec 31, 2027**; **Disallowed** for signing and **Legacy use** for verification from **Jan 1, 2028** | Applies to P-256 and Ed25519. New deployments should not sign with P-256. |
| **ECDSA P-384 (`ES384`) & P-521 (`ES512`)** | **Acceptable** (interim) | Acceptable through **Dec 31, 2028**; Deprecated 2029–2032; **Disallowed** (sign) / **Legacy use** (verify) from **Jan 1, 2033** | Valid classical interim curves where OS lacks FIPS 204 (`MLDsa.IsSupported == false`). |
| **RSA >= 2048 bits** (`PS256/384/512`, `RS256/384/512`) | **Acceptable** (interim) | Acceptable through **Dec 31, 2028**; Deprecated 2029–2032; **Disallowed** (sign) / **Legacy use** (verify) from **Jan 1, 2033** | CNSA 1.0 requires >= 3072-bit RSA with SHA-384 (`PS384`/`RS384`). |
| **HMAC-SHA2 / HMAC-SHA3** (`256/384/512`, key >= 128 bits) | **Acceptable** | Acceptable indefinitely | Covers `HS256`/`HS384`/`HS512`, `TokenSecretHashAlgorithm`, and TOTP with SHA-256/SHA-512. |
| **HMAC-SHA1** (key >= 112 bits) | **Deprecated** (MAC generation) | Deprecated for generation through **Dec 31, 2030**; **Disallowed** from **Jan 1, 2031** (verification Legacy use from 2031) | Relevant to RFC 6238 TOTP authenticator codes. |
| **SLH-DSA (FIPS 205) / Composite PQ signatures** | **Acceptable** (SLH-DSA) / draft (Composite) | Still lacks finalized IETF JOSE RFCs and GA .NET/IdentityModel JWT support | Deferral in ADR 0001 remains in effect. |

In `6.0.0`, `AdaskoTheBeAsT.Identity.Dapper.AspNetCore` already provided first-class `ML-DSA-44/65/87`, `HMAC-SHA2/SHA3` secret hashing, and opaque access tokens, but had five alignment gaps against the December 30, 2026 NIST rules:

1. `EcdsaSigningKey.Algorithm` and `JwtSigningKeyConfigurationEntry.Algorithm` defaulted to `ES256` (NIST P-256), which is now **Deprecated**.
2. Active `ES256` signing had neither compile-time deprecation nor runtime startup guardrails.
3. `EcdsaSigningKey` validated only `ecdsa.KeySize` (`256` / `384`), not the curve OID, allowing non-NIST curves of matching bit length (such as `secp256k1` or Brainpool) to pass validation.
4. NIST-acceptable interim algorithms `ES512` (P-521), `PS512`, `RS384`, and `RS512` were not exposed in the built-in signing-key enums.
5. `TotpCodeHelper` hardcoded `OtpHashMode.Sha1`, giving operators no built-in migration path off `HMAC-SHA1` ahead of the December 31, 2030 cutoff.

## Decision

We release **`7.0.0`** as a breaking major version to align defaults, validation guardrails, and algorithm support with the December 30, 2026 NIST/USG timelines:

1. **Deprecate `EcdsaSigningAlgorithm.ES256` and fail closed on active `ES256` signing:**
   - Mark `EcdsaSigningAlgorithm.ES256` with `[Obsolete]` explaining the December 30, 2026 NIST deprecation and December 31, 2027 signing cutoff.
   - Add `bool AllowDeprecatedAlgorithmForSigning { get; set; }` (default `false`) to `EcdsaSigningKey` and `JwtSigningKeyConfigurationEntry`.
   - When `CreateSecurityKey(requirePrivateKey: true)` is called for `ES256` (active issuer signing), fail closed with an actionable `InvalidOperationException` unless `AllowDeprecatedAlgorithmForSigning` is explicitly set to `true`.
   - When `CreateSecurityKey(requirePrivateKey: false)` is called (retiring verification keys with `IsActiveSigningKey = false` on the issuer or validation-only keys in resource APIs), continue accepting `ES256` with zero opt-in so rolling cutovers off `ES256` remain seamless.

2. **Move default ECDSA and configuration algorithms off `ES256` to `ES384`:**
   - Change `EcdsaSigningKey.Algorithm` default from `EcdsaSigningAlgorithm.ES256` to `EcdsaSigningAlgorithm.ES384` (NIST P-384).
   - Change `JwtSigningKeyConfigurationEntry.Algorithm` default from `JwtAlgorithmNames.ES256` to `JwtAlgorithmNames.ES384`.
   - Note: `ES384` is chosen as the class-level default because it is NIST-acceptable through December 31, 2028 and works universally across all .NET 10/11 operating systems, including hosts where `MLDsa.IsSupported` is `false`. Documentation and examples strongly recommend `ML-DSA-65` (or `ML-DSA-87` for CNSA 2.0) on PQC-capable OSes, or `AccessTokenFormat.Opaque` when zero asymmetric overhead on the HTTP wire is preferred.

3. **Enforce exact NIST prime-field curve OIDs in `EcdsaSigningKey`:**
   - Validate `ecdsa.ExportParameters(includePrivateParameters: false).Curve.Oid?.Value` against the exact NIST prime-field OIDs:
     - `ES256` -> NIST P-256 (`1.2.840.10045.3.1.7`)
     - `ES384` -> NIST P-384 (`1.3.132.0.34`)
     - `ES512` -> NIST P-521 (`1.3.132.0.35`)
   - Reject non-NIST curves (e.g., `secp256k1`, Brainpool) even when their bit length matches.

4. **Add NIST-acceptable interim ECDSA and RSA algorithms:**
   - Add `EcdsaSigningAlgorithm.ES512` (`JwtAlgorithmNames.ES512`, NIST P-521, 521-bit key).
   - Add `RsaSigningAlgorithm.PS512`, `RsaSigningAlgorithm.RS384`, and `RsaSigningAlgorithm.RS512` (`JwtAlgorithmNames.PS512`, `RS384`, `RS512`).
   - Support all new algorithms in `JwtSigningKeyConfigurationEntry.ToSigningKey()`.
   - Retain the 2048-bit RSA floor in `RsaSigningKey` to match NIST `crypto-status.json` (`>= 2048` Acceptable through 2028) while documenting >= 3072-bit RSA + `PS384`/`RS384` for CNSA 1.0 interim compliance.

5. **Add configurable TOTP hash algorithm (`TotpHashAlgorithm`):**
   - Introduce `TotpHashAlgorithm` (`Sha1`, `Sha256`, `Sha512`) and `IdentityJwtMfaOptions.AuthenticatorHashAlgorithm` (default `TotpHashAlgorithm.Sha1`).
   - Keep `Sha1` as the default so consumer mobile authenticators that ignore the `otpauth://` `algorithm` query parameter (such as older Google Authenticator or Apple/Microsoft clients) do not silently break on upgrade.
   - When configured to `Sha256` or `Sha512`, generate RFC 6238-sized secrets (32 bytes for SHA-256, 64 bytes for SHA-512; unpadded Base32), emit `&algorithm=SHA256` or `&algorithm=SHA512` in `otpauth://` URIs, and validate codes using the corresponding `OtpHashMode`.
   - Validate `Mfa.AuthenticatorHashAlgorithm` at startup in `IdentityJwtOptionsValidator`.

6. **CNSA 2.0 Profile Guidance (Documentation):**
   - Document the CNSA 2.0 deployment profile supported out of the box: `MlDsaSigningAlgorithm.MLDsa87` (or `AccessTokenFormat.Opaque`), `TokenSecretHashAlgorithm.HmacSha384` / `HmacSha512` (with >= 48 / 64 bytes of key entropy), `OpaqueTokenByteCount >= 32`, and `TotpHashAlgorithm.Sha512` (or `Sha256` where client-supported).

7. **Reaffirm ADR 0001:**
   - Composite ML-DSA and SLH-DSA remain deferred pending finalized IETF JOSE RFCs and GA .NET / `Microsoft.IdentityModel.Tokens` primitives; `CustomSigningKey` and custom key providers remain the supported extension hook.

## Why a Major Version (`7.0.0`)

This release introduces deliberate, security-driven breaking changes to public defaults and runtime validation:

- `EcdsaSigningKey.Algorithm` and `JwtSigningKeyConfigurationEntry.Algorithm` now default to `ES384` instead of `ES256`. Callers constructing `new EcdsaSigningKey { Pem = p256Pem }` without specifying `Algorithm` will now fail validation against the P-384 curve check.
- Active `ES256` signing fails closed at startup unless `AllowDeprecatedAlgorithmForSigning = true` is explicitly set.
- `EcdsaSigningAlgorithm.ES256` emits compiler warning `CS0618` (which fails builds using `TreatWarningsAsErrors`).
- Non-NIST EC curves (such as `secp256k1` or Brainpool) are now rejected by `EcdsaSigningKey`.

No database schema changes are required when upgrading from `6.0.0` to `7.0.0`.

## Consequences

- New deployments default to NIST-acceptable cryptography (`ML-DSA-65`/`87` recommended; `ES384` as universal classical interim default) and cannot accidentally ship deprecated `ES256` active signing or non-NIST EC curves.
- Existing `6.0.0` deployments can migrate cleanly without downtime by keeping retiring `ES256` verification keys (`IsActiveSigningKey = false`) alongside new `ML-DSA-65`/`87` or `ES384`/`ES512` active signing keys, or temporarily setting `AllowDeprecatedAlgorithmForSigning = true` during transition before January 1, 2028.
- Regulated and enterprise deployments can switch authenticator TOTP to `HMAC-SHA256` or `HMAC-SHA512` years ahead of NIST's December 31, 2030 `HMAC-SHA1` cutoff.
- In a future major release prior to January 1, 2028, active `ES256` signing support can be removed entirely while retaining legacy verification only if needed.
