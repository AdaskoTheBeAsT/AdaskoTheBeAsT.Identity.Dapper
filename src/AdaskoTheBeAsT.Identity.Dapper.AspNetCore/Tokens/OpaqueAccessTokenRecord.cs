using System;
using System.Collections.Generic;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

public sealed record OpaqueAccessTokenRecord(
    Guid Id,
    string TokenHash,
    string HashKeyId,
    string JwtId,
    string SessionId,
    string UserId,
    string Issuer,
    IReadOnlyList<string> Audiences,
    IReadOnlyList<string> AuthenticationMethods,
    IReadOnlyList<OpaqueAccessTokenClaim> Claims,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc = null,
    string? RevocationReason = null);
