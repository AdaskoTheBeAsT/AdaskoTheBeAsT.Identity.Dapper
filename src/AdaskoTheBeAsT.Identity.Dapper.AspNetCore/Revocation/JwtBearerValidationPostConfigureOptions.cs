using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Models;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Revocation;

public sealed class JwtBearerValidationPostConfigureOptions : IPostConfigureOptions<JwtBearerOptions>
{
    private const string InvalidTokenError = "invalid_token";

    private const string RevokedTokenDetail = "The access token or session has been revoked.";

    private const string ChallengeDetailItemKey = "AdaskoTheBeAsT.Identity.Dapper.AspNetCore.ChallengeDetail";

    private readonly IOptions<IdentityJwtValidationOptions> _validationOptions;
    private readonly IJwtValidationKeysProvider _keysProvider;
    private readonly ITokenSecretHasher? _secretHasher;
    private readonly IOpaqueAccessTokenStore? _opaqueStore;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public JwtBearerValidationPostConfigureOptions(
        IOptions<IdentityJwtValidationOptions> validationOptions,
        IJwtValidationKeysProvider keysProvider,
        ITokenSecretHasher? secretHasher = null,
        IOpaqueAccessTokenStore? opaqueStore = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(validationOptions);
        ArgumentNullException.ThrowIfNull(keysProvider);
        _validationOptions = validationOptions;
        _keysProvider = keysProvider;
        _secretHasher = secretHasher;
        _opaqueStore = opaqueStore;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public JwtBearerValidationPostConfigureOptions(
        IOptions<IdentityJwtValidationOptions> validationOptions,
        IJwtValidationKeysProvider keysProvider,
        TimeProvider? timeProvider)
        : this(validationOptions, keysProvider, secretHasher: null, opaqueStore: null, timeProvider)
    {
    }

    public void PostConfigure(
        string? name,
        JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var cfg = _validationOptions.Value;
        if (!string.Equals(name, cfg.AuthenticationScheme, StringComparison.Ordinal))
        {
            return;
        }

        options.TimeProvider ??= _timeProvider;
        options.MapInboundClaims = cfg.MapInboundClaims;

        var effectiveMode = IdentityJwtValidationOptionsValidator.ResolveEffectiveValidationMode(cfg);
        ConfigureTokenHandlersAndParameters(options, cfg, effectiveMode);

        options.Events ??= new JwtBearerEvents();
        ChainTokenValidated(options.Events, cfg);
        ChainChallenge(options.Events, options.Challenge);
        ChainForbidden(options.Events);
    }

    private static string? ExtractAlgorithm(
        string? rawToken,
        SecurityToken? securityToken)
    {
        if (securityToken is JsonWebToken jsonWebToken)
        {
            return jsonWebToken.Alg;
        }

        if (securityToken is JwtSecurityToken legacyJwt)
        {
            return legacyJwt.Header.Alg;
        }

        if (!string.IsNullOrWhiteSpace(rawToken))
        {
            var handler = new JsonWebTokenHandler();
            if (handler.CanReadToken(rawToken))
            {
                return handler.ReadJsonWebToken(rawToken).Alg;
            }
        }

        return null;
    }

    private static void ChainTokenValidated(
        JwtBearerEvents events,
        IdentityJwtValidationOptions cfg)
    {
        var existingHandler = events.OnTokenValidated;
        events.OnTokenValidated = async context =>
        {
            if (existingHandler != null)
            {
                await existingHandler(context).ConfigureAwait(false);
                if (context.Result != null)
                {
                    return;
                }
            }

            await EnforceRevocationCheckAsync(context, cfg).ConfigureAwait(false);
        };
    }

    private static void ChainChallenge(
        JwtBearerEvents events,
        string challengeScheme)
    {
        var existingChallenge = events.OnChallenge;
        events.OnChallenge = async context =>
        {
            if (existingChallenge != null)
            {
                await existingChallenge(context).ConfigureAwait(false);
                if (context.Handled || context.Response.HasStarted)
                {
                    return;
                }
            }

            if (context.Response.HasStarted)
            {
                return;
            }

            context.HandleResponse();
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            AppendWwwAuthenticateHeader(context, challengeScheme);

            if (HttpMethods.IsHead(context.Request.Method))
            {
                return;
            }

            var (errorCode, detail) = ResolveChallengeDetails(context);
            var problem = Results.Problem(
                detail: detail,
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Unauthorized",
                extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [IdentityJwtProblemDetailsDefaults.ErrorExtensionKey] = errorCode,
                });

            await problem.ExecuteAsync(context.HttpContext).ConfigureAwait(false);
        };
    }

    private static void ChainForbidden(JwtBearerEvents events)
    {
        var existingForbidden = events.OnForbidden;
        events.OnForbidden = async context =>
        {
            if (existingForbidden != null)
            {
                await existingForbidden(context).ConfigureAwait(false);
            }

            if (context.Response.HasStarted)
            {
                return;
            }

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            if (HttpMethods.IsHead(context.Request.Method))
            {
                return;
            }

            var problem = Results.Problem(
                detail: "You do not have permission to access this resource.",
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [IdentityJwtProblemDetailsDefaults.ErrorExtensionKey] = "forbidden",
                });

            await problem.ExecuteAsync(context.HttpContext).ConfigureAwait(false);
        };
    }

    private static void AppendWwwAuthenticateHeader(
        JwtBearerChallengeContext context,
        string challengeScheme)
    {
        var scheme = string.IsNullOrWhiteSpace(challengeScheme)
            ? JwtBearerDefaults.AuthenticationScheme
            : challengeScheme;

        if (string.IsNullOrWhiteSpace(context.Error) && context.AuthenticateFailure == null)
        {
            context.Response.Headers.Append(HeaderNames.WWWAuthenticate, scheme);
            return;
        }

        var errorToken = IsSafeHeaderToken(context.Error) ? context.Error! : InvalidTokenError;
        context.Response.Headers.Append(HeaderNames.WWWAuthenticate, $"{scheme} error=\"{errorToken}\"");
    }

    private static bool IsSafeHeaderToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        foreach (var ch in value)
        {
            var valid = (ch >= 'a' && ch <= 'z') ||
                        (ch >= 'A' && ch <= 'Z') ||
                        (ch >= '0' && ch <= '9') ||
                        ch == '_' ||
                        ch == '-';
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }

    private static (string ErrorCode, string Detail) ResolveChallengeDetails(JwtBearerChallengeContext context)
    {
        if (context.HttpContext.Items.TryGetValue(ChallengeDetailItemKey, out var itemObj) &&
            itemObj is string explicitDetail)
        {
            return (InvalidTokenError, explicitDetail);
        }

        if (context.AuthenticateFailure is SecurityTokenExpiredException)
        {
            return (InvalidTokenError, "The access token has expired.");
        }

        if (context.AuthenticateFailure is SecurityTokenValidationException validationEx &&
            string.Equals(validationEx.Message, RevokedTokenDetail, StringComparison.Ordinal))
        {
            return (InvalidTokenError, RevokedTokenDetail);
        }

        if (context.AuthenticateFailure != null || !string.IsNullOrWhiteSpace(context.Error))
        {
            var code = !string.IsNullOrWhiteSpace(context.Error) ? context.Error : InvalidTokenError;
            return (code, "The access token is invalid.");
        }

        return ("unauthorized", "Authentication is required to access this resource.");
    }

    private static async Task EnforceRevocationCheckAsync(
        TokenValidatedContext context,
        IdentityJwtValidationOptions cfg)
    {
        var store = context.HttpContext.RequestServices.GetService<ITokenRevocationStore>();
        if (store == null)
        {
            return;
        }

        var checkContext = ExtractCheckContext(context.SecurityToken, cfg.Issuer);
        try
        {
            var revoked = await store.IsRevokedAsync(checkContext, context.HttpContext.RequestAborted).ConfigureAwait(false);
            if (revoked)
            {
                context.HttpContext.Items[ChallengeDetailItemKey] = RevokedTokenDetail;
                context.Fail(RevokedTokenDetail);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var logger = context.HttpContext.RequestServices
                .GetService<ILoggerFactory>()?
                .CreateLogger<JwtBearerValidationPostConfigureOptions>();
            if (logger != null)
            {
                LogRevocationStoreFailure(logger, cfg.FailureMode, ex);
            }

            if (cfg.FailureMode == RevocationFailureMode.FailClosed)
            {
                context.HttpContext.Items[ChallengeDetailItemKey] = "Token revocation verification failed.";
                context.Fail("Token revocation verification failed.");
            }
        }
    }

    private static TokenRevocationCheckContext ExtractCheckContext(
        SecurityToken securityToken,
        string fallbackIssuer)
    {
        if (securityToken is OpaqueSecurityToken opaqueToken)
        {
            var issuer = string.IsNullOrWhiteSpace(opaqueToken.Issuer) ? fallbackIssuer : opaqueToken.Issuer;
            return new TokenRevocationCheckContext(
                issuer,
                opaqueToken.Id,
                opaqueToken.SessionId,
                opaqueToken.Subject,
                opaqueToken.IssuedAtUtc);
        }

        if (securityToken is JsonWebToken jsonWebToken)
        {
            var issuer = string.IsNullOrWhiteSpace(jsonWebToken.Issuer) ? fallbackIssuer : jsonWebToken.Issuer;
            var jti = jsonWebToken.Id;
            var sub = jsonWebToken.Subject;
            var sid = jsonWebToken.TryGetPayloadValue<string>(IdentityJwtClaimTypes.SessionId, out var sidVal) ? sidVal : null;
            DateTimeOffset? issuedAt = jsonWebToken.IssuedAt != DateTime.MinValue
                ? new DateTimeOffset(DateTime.SpecifyKind(jsonWebToken.IssuedAt, DateTimeKind.Utc))
                : null;
            return new TokenRevocationCheckContext(issuer, jti, sid, sub, issuedAt);
        }

        if (securityToken is JwtSecurityToken legacyJwt)
        {
            var issuer = string.IsNullOrWhiteSpace(legacyJwt.Issuer) ? fallbackIssuer : legacyJwt.Issuer;
            var jti = legacyJwt.Id;
            var sub = legacyJwt.Subject;
            var sid = legacyJwt.Claims.FirstOrDefault(
                c => string.Equals(c.Type, IdentityJwtClaimTypes.SessionId, StringComparison.Ordinal))?.Value;
            DateTimeOffset? issuedAt = legacyJwt.IssuedAt != DateTime.MinValue
                ? new DateTimeOffset(DateTime.SpecifyKind(legacyJwt.IssuedAt, DateTimeKind.Utc))
                : null;
            return new TokenRevocationCheckContext(issuer, jti, sid, sub, issuedAt);
        }

        return new TokenRevocationCheckContext(fallbackIssuer, JwtId: null, SessionId: null, UserId: null, IssuedAtUtc: null);
    }

    private static void LogRevocationStoreFailure(
        ILogger logger,
        RevocationFailureMode failureMode,
        Exception exception)
    {
        if (logger.IsEnabled(LogLevel.Error))
        {
            logger.LogError(
                exception,
                "Token revocation store check failed under mode {FailureMode}.",
                failureMode);
        }
    }

    private void ConfigureTokenHandlersAndParameters(
        JwtBearerOptions options,
        IdentityJwtValidationOptions cfg,
        AccessTokenValidationMode effectiveMode)
    {
        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = cfg.Issuer,
            ValidateAudience = true,
            ValidAudiences = cfg.Audiences.ToArray(),
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            ClockSkew = cfg.ClockSkew,
            LifetimeValidator = ValidateLifetimeWithTimeProvider,
        };

        if (effectiveMode is AccessTokenValidationMode.OpaqueOnly or AccessTokenValidationMode.JwtOrOpaque &&
            options.UseSecurityTokenValidators)
        {
            throw new InvalidOperationException(
                "JwtBearerOptions.UseSecurityTokenValidators = true is incompatible with OpaqueOnly and JwtOrOpaque access token validation modes. Use the default TokenHandler pipeline instead.");
        }

        if (effectiveMode == AccessTokenValidationMode.OpaqueOnly)
        {
            options.TokenHandlers.Clear();
            options.TokenHandlers.Add(CreateOpaqueTokenHandler());
        }
        else
        {
            parameters.ValidAlgorithms = _keysProvider.GetValidAlgorithms();
            parameters.TryAllIssuerSigningKeys = false;

            // Resolve signing keys solely through IssuerSigningKeyResolver (without populating
            // IssuerSigningKeys) so IdentityModel never falls back to trying mismatched (kid, alg) keys.
            parameters.IssuerSigningKeyResolver = (rawToken, securityToken, kid, _) =>
                _keysProvider.ResolveValidationKeys(kid, ExtractAlgorithm(rawToken, securityToken));

            if (effectiveMode == AccessTokenValidationMode.JwtOrOpaque)
            {
                var existingJwtHandler = options.TokenHandlers.OfType<JsonWebTokenHandler>().FirstOrDefault()
                    ?? new JsonWebTokenHandler();
                options.TokenHandlers.Clear();
                options.TokenHandlers.Add(new HybridAccessTokenHandler(existingJwtHandler, CreateOpaqueTokenHandler()));
            }
        }

        options.TokenValidationParameters = parameters;
    }

    private OpaqueAccessTokenHandler CreateOpaqueTokenHandler()
    {
        if (_secretHasher == null || _opaqueStore == null)
        {
            throw new InvalidOperationException(
                "Opaque access token validation requires ITokenSecretHasher and IOpaqueAccessTokenStore to be registered.");
        }

        return new OpaqueAccessTokenHandler(_validationOptions, _secretHasher, _opaqueStore, _timeProvider);
    }

    private bool ValidateLifetimeWithTimeProvider(
        DateTime? notBefore,
        DateTime? expires,
        SecurityToken? securityToken,
        TokenValidationParameters validationParameters)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var skew = validationParameters.ClockSkew;
        if (notBefore.HasValue && now + skew < DateTime.SpecifyKind(notBefore.Value, DateTimeKind.Utc))
        {
            return false;
        }

        return expires.HasValue && now - skew < DateTime.SpecifyKind(expires.Value, DateTimeKind.Utc);
    }
}
