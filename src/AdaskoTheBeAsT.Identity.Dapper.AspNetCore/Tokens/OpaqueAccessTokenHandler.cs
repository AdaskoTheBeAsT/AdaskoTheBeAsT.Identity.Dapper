using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

public sealed class OpaqueAccessTokenHandler : TokenHandler
{
    private readonly IOptions<IdentityJwtValidationOptions> _validationOptions;
    private readonly ITokenSecretHasher _secretHasher;
    private readonly IOpaqueAccessTokenStore _opaqueStore;
    private readonly TimeProvider _timeProvider;

    public OpaqueAccessTokenHandler(
        IOptions<IdentityJwtValidationOptions> validationOptions,
        ITokenSecretHasher secretHasher,
        IOpaqueAccessTokenStore opaqueStore,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(validationOptions);
        ArgumentNullException.ThrowIfNull(secretHasher);
        ArgumentNullException.ThrowIfNull(opaqueStore);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _validationOptions = validationOptions;
        _secretHasher = secretHasher;
        _opaqueStore = opaqueStore;
        _timeProvider = timeProvider;
    }

    public static bool CanReadToken(string token) =>
        !string.IsNullOrWhiteSpace(token) &&
        !token.Contains('.', StringComparison.Ordinal);

    public override async Task<TokenValidationResult> ValidateTokenAsync(
        string token,
        TokenValidationParameters validationParameters)
    {
        ArgumentNullException.ThrowIfNull(validationParameters);

        if (!CanReadToken(token))
        {
            return CreateFailure(new SecurityTokenMalformedException("Token is not a valid opaque access token."));
        }

        var cfg = _validationOptions.Value;
        if (!string.IsNullOrEmpty(cfg.OpaqueAccessTokenPrefix) &&
            !token.StartsWith(cfg.OpaqueAccessTokenPrefix, StringComparison.Ordinal))
        {
            return CreateFailure(new SecurityTokenMalformedException("Opaque access token prefix does not match."));
        }

        var record = await FindRecordAsync(token).ConfigureAwait(false);
        if (record == null)
        {
            return CreateFailure(new SecurityTokenValidationException("Opaque access token was not found."));
        }

        var validationFailure = ValidateRecord(record, validationParameters);
        if (validationFailure != null)
        {
            return validationFailure;
        }

        var securityToken = new OpaqueSecurityToken(
            record.JwtId,
            record.Issuer,
            record.SessionId,
            record.UserId,
            record.IssuedAtUtc,
            record.ExpiresAtUtc);

        return new TokenValidationResult
        {
            IsValid = true,
            ClaimsIdentity = BuildClaimsIdentity(record, securityToken, validationParameters),
            SecurityToken = securityToken,
        };
    }

    private static TokenValidationResult CreateFailure(Exception exception) =>
        new()
        {
            IsValid = false,
            Exception = exception,
        };

    private static bool HasMatchingAudience(
        IReadOnlyList<string> tokenAudiences,
        TokenValidationParameters parameters)
    {
        if (tokenAudiences.Count == 0)
        {
            return false;
        }

        var validAudiences = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(parameters.ValidAudience))
        {
            validAudiences.Add(parameters.ValidAudience);
        }

        if (parameters.ValidAudiences != null)
        {
            foreach (var aud in parameters.ValidAudiences.Where(aud => !string.IsNullOrWhiteSpace(aud)))
            {
                validAudiences.Add(aud);
            }
        }

        return tokenAudiences.Any(validAudiences.Contains);
    }

    private static ClaimsIdentity BuildClaimsIdentity(
        OpaqueAccessTokenRecord record,
        OpaqueSecurityToken securityToken,
        TokenValidationParameters validationParameters)
    {
        var identity = validationParameters.CreateClaimsIdentity(securityToken, record.Issuer);
        var claims = new List<Claim>(record.Claims.Count + record.AuthenticationMethods.Count + record.Audiences.Count + 8);
        foreach (var item in record.Claims)
        {
            claims.Add(new Claim(item.Type, item.Value, item.ValueType, record.Issuer));
        }

        claims.Add(new Claim(IdentityJwtClaimTypes.Subject, record.UserId, ClaimValueTypes.String, record.Issuer));
        claims.Add(new Claim(ClaimTypes.NameIdentifier, record.UserId, ClaimValueTypes.String, record.Issuer));
        claims.Add(new Claim(IdentityJwtClaimTypes.JwtId, record.JwtId, ClaimValueTypes.String, record.Issuer));
        claims.Add(new Claim(IdentityJwtClaimTypes.SessionId, record.SessionId, ClaimValueTypes.String, record.Issuer));
        claims.Add(new Claim(IdentityJwtClaimTypes.Issuer, record.Issuer, ClaimValueTypes.String, record.Issuer));
        claims.Add(new Claim(
            IdentityJwtClaimTypes.IssuedAt,
            record.IssuedAtUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            ClaimValueTypes.Integer64,
            record.Issuer));
        claims.Add(new Claim(
            IdentityJwtClaimTypes.NotBefore,
            record.IssuedAtUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            ClaimValueTypes.Integer64,
            record.Issuer));
        claims.Add(new Claim(
            IdentityJwtClaimTypes.Expiration,
            record.ExpiresAtUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            ClaimValueTypes.Integer64,
            record.Issuer));

        foreach (var aud in record.Audiences)
        {
            claims.Add(new Claim(IdentityJwtClaimTypes.Audience, aud, ClaimValueTypes.String, record.Issuer));
        }

        foreach (var amr in record.AuthenticationMethods)
        {
            claims.Add(new Claim(IdentityJwtClaimTypes.AuthenticationMethods, amr, ClaimValueTypes.String, record.Issuer));
        }

        identity.AddClaims(claims);
        return identity;
    }

    private async Task<OpaqueAccessTokenRecord?> FindRecordAsync(string token)
    {
        foreach (var candidate in _secretHasher.ComputeCandidateTokenHashes(token))
        {
            var found = await _opaqueStore
                .FindByHashAsync(candidate.HashHex, CancellationToken.None)
                .ConfigureAwait(false);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    private TokenValidationResult? ValidateRecord(
        OpaqueAccessTokenRecord record,
        TokenValidationParameters validationParameters)
    {
        if (record.RevokedAtUtc.HasValue)
        {
            return CreateFailure(new SecurityTokenValidationException("The access token or session has been revoked."));
        }

        var now = _timeProvider.GetUtcNow();
        var skew = validationParameters.ClockSkew;
        if (now + skew < record.IssuedAtUtc)
        {
            return CreateFailure(new SecurityTokenNotYetValidException("The access token is not yet valid."));
        }

        if (now - skew >= record.ExpiresAtUtc)
        {
            return CreateFailure(new SecurityTokenExpiredException("The access token has expired."));
        }

        if (validationParameters.ValidateIssuer &&
            !string.Equals(record.Issuer, validationParameters.ValidIssuer, StringComparison.Ordinal))
        {
            return CreateFailure(new SecurityTokenInvalidIssuerException("Opaque access token issuer is invalid."));
        }

        if (validationParameters.ValidateAudience && !HasMatchingAudience(record.Audiences, validationParameters))
        {
            return CreateFailure(new SecurityTokenInvalidAudienceException("Opaque access token audience is invalid."));
        }

        return null;
    }
}
