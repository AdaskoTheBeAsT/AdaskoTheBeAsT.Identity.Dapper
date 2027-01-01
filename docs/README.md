# Developer guides

Choose a path depending on what you're building. Generated Identity stores and JWT authentication are independent; you can adopt either or both.

| I want to… | Start here |
| --- | --- |
| Use Dapper for ASP.NET Core Identity users, roles, and claims | [Identity quick start](../README.md#-quick-start) |
| Try authentication and MFA without setting up a database server | [Run the Angular or React sample](../samples/JwtSpa/README.md) |
| Issue JWTs (ML-DSA / ECDSA / RSA / HMAC), opaque access tokens, or validate in a separate API | [JWT issuance, sessions, and resource APIs](jwt-and-sessions.md) |
| Review NIST December 2026 PQC algorithm timelines and 7.0.0 defaults | [ADR 0002: Align algorithms with NIST Dec 2026 PQC timelines](adr/0002-align-algorithms-with-nist-dec-2026-pqc-timelines.md) |
| Understand why Composite ML-DSA and SLH-DSA are deferred in 6.0.0 / 7.0.0 | [ADR 0001: Defer Composite ML-DSA and SLH-DSA](adr/0001-defer-composite-mldsa-and-slh-dsa.md) |
| Add an authenticator, recovery codes, email/SMS, or step-up authorization | [MFA guide](mfa.md) |
| Look up a route or JSON payload | [HTTP endpoint reference](auth-api.md) |
| Persist sessions and revoked tokens in a database | [JWT persistence and providers](jwt-persistence.md) |
| Save nested user profiles or organize app entities in private folders | [User profiles and private folders](user-data.md) |
| Keep backend permissions and data scopes out of browser tokens | [Claim catalogs and request enrichment](claim-catalog.md) |
| Add login to an existing SPA | [Browser integration](browser-integration.md) · [Angular](angular-jwt-mfa-recipe.md) · [React](react-jwt-mfa-recipe.md) |
| Upgrade an existing app | [Migration guide](../MIGRATION.md) |
