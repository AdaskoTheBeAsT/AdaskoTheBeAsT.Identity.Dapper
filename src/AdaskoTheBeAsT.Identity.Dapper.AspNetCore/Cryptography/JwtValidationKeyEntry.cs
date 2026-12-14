using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;

public sealed record JwtValidationKeyEntry(
    string Kid,
    SecurityKey Key,
    string Algorithm,
    bool IsPostQuantum);
