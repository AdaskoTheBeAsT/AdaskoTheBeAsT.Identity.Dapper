using System;
using System.Linq;
using System.Security.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Services;

internal static class JwtSessionClaims
{
    public static string? ExtractUserId(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        return principal.FindFirstValue(IdentityJwtClaimTypes.Subject)
               ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
    }

    public static string? ExtractSessionId(ClaimsPrincipal? principal) =>
        principal?.FindFirstValue(IdentityJwtClaimTypes.SessionId)
        ?? principal?.FindFirstValue(ClaimTypes.Sid);

    public static string? ExtractJwtId(ClaimsPrincipal? principal) =>
        principal?.FindFirstValue(IdentityJwtClaimTypes.JwtId);

    public static bool HasMfaAssurance(ClaimsPrincipal? principal) =>
        principal?.Claims.Any(c =>
            (string.Equals(c.Type, IdentityJwtClaimTypes.AuthenticationMethods, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(c.Type, IdentityJwtClaimTypes.MappedAuthenticationMethods, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(c.Type, ClaimTypes.AuthenticationMethod, StringComparison.OrdinalIgnoreCase)) &&
            string.Equals(c.Value, "mfa", StringComparison.OrdinalIgnoreCase)) == true;
}
