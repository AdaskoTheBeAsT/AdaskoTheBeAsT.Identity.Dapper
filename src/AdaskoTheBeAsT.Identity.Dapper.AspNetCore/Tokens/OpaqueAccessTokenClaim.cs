using System.Security.Claims;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

public sealed record OpaqueAccessTokenClaim(
    string Type,
    string Value,
    string ValueType = ClaimValueTypes.String);
