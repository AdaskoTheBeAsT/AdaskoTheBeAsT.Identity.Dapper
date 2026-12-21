namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public enum AccessTokenValidationMode
{
    Automatic = 0,
    JwtOnly = 1,
    OpaqueOnly = 2,
    JwtOrOpaque = 3,
}
