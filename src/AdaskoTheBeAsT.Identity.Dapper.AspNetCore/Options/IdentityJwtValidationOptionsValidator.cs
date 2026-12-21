using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class IdentityJwtValidationOptionsValidator : IValidateOptions<IdentityJwtValidationOptions>
{
    private readonly IHostEnvironment? _environment;

    public IdentityJwtValidationOptionsValidator(IHostEnvironment? environment = null)
    {
        _environment = environment;
    }

    public ValidateOptionsResult Validate(
        string? name,
        IdentityJwtValidationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = ValidateCore(options, _environment, requireActiveSigningKey: false);
        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    internal static AccessTokenValidationMode ResolveEffectiveValidationMode(IdentityJwtValidationOptions options)
    {
        if (options.AccessTokenValidationMode != AccessTokenValidationMode.Automatic)
        {
            return options.AccessTokenValidationMode;
        }

        if (options is IdentityJwtOptions issuerOptions &&
            issuerOptions.AccessTokenFormat == AccessTokenFormat.Opaque)
        {
            return AccessTokenValidationMode.OpaqueOnly;
        }

        return AccessTokenValidationMode.JwtOnly;
    }

    internal static int GetMinimumHashKeyBytes(TokenSecretHashAlgorithm algorithm) =>
        algorithm switch
        {
            TokenSecretHashAlgorithm.HmacSha256 or TokenSecretHashAlgorithm.HmacSha3_256 => 32,
            TokenSecretHashAlgorithm.HmacSha384 or TokenSecretHashAlgorithm.HmacSha3_384 => 48,
            TokenSecretHashAlgorithm.HmacSha512 or TokenSecretHashAlgorithm.HmacSha3_512 => 64,
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unsupported token secret hash algorithm."),
        };

    internal static bool IsHashAlgorithmSupported(TokenSecretHashAlgorithm algorithm) =>
        algorithm switch
        {
            TokenSecretHashAlgorithm.HmacSha256 or
            TokenSecretHashAlgorithm.HmacSha384 or
            TokenSecretHashAlgorithm.HmacSha512 => true,
            TokenSecretHashAlgorithm.HmacSha3_256 => HMACSHA3_256.IsSupported,
            TokenSecretHashAlgorithm.HmacSha3_384 => HMACSHA3_384.IsSupported,
            TokenSecretHashAlgorithm.HmacSha3_512 => HMACSHA3_512.IsSupported,
            _ => false,
        };

    internal static List<string> ValidateCore(
        IdentityJwtValidationOptions options,
        IHostEnvironment? environment,
        bool requireActiveSigningKey)
    {
        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.AuthenticationScheme))
        {
            failures.Add("AuthenticationScheme must be specified.");
        }

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add("Issuer must be specified.");
        }

        if (options.Audiences.Count == 0)
        {
            failures.Add("At least one Audience must be specified.");
        }
        else if (options.Audiences.Any(string.IsNullOrWhiteSpace))
        {
            failures.Add("Audiences cannot contain empty values.");
        }

        if (options.ClockSkew < TimeSpan.Zero || options.ClockSkew > TimeSpan.FromMinutes(15))
        {
            failures.Add("ClockSkew must be between 0 and 15 minutes.");
        }

        ValidateOpaqueTokenOptions(options, failures);
        ValidateClaimKinds(options.ClaimKinds, failures);

        var effectiveMode = ResolveEffectiveValidationMode(options);
        var isDevelopment = environment?.IsDevelopment() == true;
        ValidateSigningKeys(options, effectiveMode, isDevelopment, requireActiveSigningKey, failures);

        var requiresTokenHashing = options is IdentityJwtOptions ||
                                   effectiveMode is AccessTokenValidationMode.OpaqueOnly or AccessTokenValidationMode.JwtOrOpaque;
        if (requiresTokenHashing)
        {
            var allowUnkeyed = options is IdentityJwtOptions issuerOptions
                ? issuerOptions.AllowUnkeyedSha256InDevelopment &&
                  isDevelopment &&
                  !issuerOptions.Mfa.AllowEmailMfa &&
                  !issuerOptions.Mfa.AllowSmsMfa
                : options.AllowUnkeyedSha256InDevelopment && isDevelopment;
            ValidateTokenHashKeys(options, isDevelopment, allowUnkeyed, failures);
        }

        return failures;
    }

    internal static void ValidateTokenHashKeys(
        IdentityJwtValidationOptions options,
        bool isDevelopment,
        bool allowUnkeyedInDevelopment,
        List<string> failures)
    {
        if (!IsHashAlgorithmSupported(options.TokenHashAlgorithm))
        {
            failures.Add(
                $"TokenHashAlgorithm '{options.TokenHashAlgorithm}' is not supported by the underlying operating system cryptography library.");
        }

        var minKeyBytes = GetMinimumHashKeyBytes(options.TokenHashAlgorithm);
        var hasValidHashKey = !string.IsNullOrWhiteSpace(options.TokenHashKey) &&
                              Encoding.UTF8.GetByteCount(options.TokenHashKey) >= minKeyBytes;

        if (!hasValidHashKey)
        {
            if (allowUnkeyedInDevelopment && options.TokenHashAlgorithm == TokenSecretHashAlgorithm.HmacSha256)
            {
                return;
            }

            failures.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"TokenHashKey must contain at least {minKeyBytes} UTF-8 bytes for {options.TokenHashAlgorithm} token and OTP hashing."));
        }
        else if (!isDevelopment &&
                 JwtKeyMaterialHelper.IsDemoKey(Encoding.UTF8.GetBytes(options.TokenHashKey!)))
        {
            failures.Add(
                "The public demo key cannot be used as TokenHashKey outside Development.");
        }

        ValidatePreviousTokenHashKeys(options, isDevelopment, failures);
    }

    private static void ValidatePreviousTokenHashKeys(
        IdentityJwtValidationOptions options,
        bool isDevelopment,
        List<string> failures)
    {
        var seenKeyIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var prev in options.PreviousTokenHashKeys)
        {
            if (string.IsNullOrWhiteSpace(prev.KeyId))
            {
                failures.Add("Every entry in PreviousTokenHashKeys must specify a non-empty KeyId.");
                continue;
            }

            if (!seenKeyIds.Add(prev.KeyId))
            {
                failures.Add($"Duplicate PreviousTokenHashKeys KeyId '{prev.KeyId}' is not allowed.");
            }

            if (!IsHashAlgorithmSupported(prev.Algorithm))
            {
                failures.Add(
                    $"PreviousTokenHashKeys entry '{prev.KeyId}' algorithm '{prev.Algorithm}' is not supported by the underlying operating system cryptography library.");
            }

            var minBytes = GetMinimumHashKeyBytes(prev.Algorithm);
            if (string.IsNullOrWhiteSpace(prev.Key) || Encoding.UTF8.GetByteCount(prev.Key) < minBytes)
            {
                failures.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"PreviousTokenHashKeys entry '{prev.KeyId}' must contain at least {minBytes} UTF-8 bytes for {prev.Algorithm}."));
                continue;
            }

            if (!isDevelopment && JwtKeyMaterialHelper.IsDemoKey(Encoding.UTF8.GetBytes(prev.Key)))
            {
                failures.Add(
                    $"The public demo key cannot be used in PreviousTokenHashKeys entry '{prev.KeyId}' outside Development.");
            }
        }
    }

    private static void ValidateOpaqueTokenOptions(
        IdentityJwtValidationOptions options,
        List<string> failures)
    {
        if (options.OpaqueTokenByteCount is < 16 or > 128)
        {
            failures.Add("OpaqueTokenByteCount must be between 16 and 128 bytes.");
        }

        if (options.InMemoryOpaqueAccessTokenCapacity <= 0)
        {
            failures.Add("InMemoryOpaqueAccessTokenCapacity must be positive.");
        }

        if (string.IsNullOrWhiteSpace(options.OpaqueAccessTokenPrefix) ||
            options.OpaqueAccessTokenPrefix.Contains('.', StringComparison.Ordinal) ||
            options.OpaqueAccessTokenPrefix.Any(char.IsWhiteSpace))
        {
            failures.Add("OpaqueAccessTokenPrefix must be non-empty and cannot contain dots or whitespace.");
        }
    }

    private static void ValidateClaimKinds(
        IdentityJwtClaimKindOptions claimKinds,
        List<string> failures)
    {
        if (claimKinds.CacheDuration < TimeSpan.Zero)
        {
            failures.Add("ClaimKinds.CacheDuration cannot be negative.");
        }

        if (claimKinds.AccessTokenClaimKinds.Any(string.IsNullOrWhiteSpace))
        {
            failures.Add("ClaimKinds.AccessTokenClaimKinds cannot contain empty values.");
        }

        if (claimKinds.TransformationClaimKinds.Any(string.IsNullOrWhiteSpace))
        {
            failures.Add("ClaimKinds.TransformationClaimKinds cannot contain empty values.");
        }
    }

    private static void ValidateSigningKeys(
        IdentityJwtValidationOptions options,
        AccessTokenValidationMode effectiveMode,
        bool isDevelopment,
        bool requireActiveSigningKey,
        List<string> failures)
    {
        var requireActive = requireActiveSigningKey &&
                            !options.UseCustomKeyProviders &&
                            (options is not IdentityJwtOptions iss || iss.AccessTokenFormat == AccessTokenFormat.Jwt);

        if (options.SigningKeys.Count == 0)
        {
            if (RequiresSigningKeys(options, effectiveMode))
            {
                failures.Add(
                    "At least one JwtSigningKey must be configured in SigningKeys (or enable UseCustomKeyProviders when supplying custom key providers).");
            }

            return;
        }

        var seenKids = new HashSet<string>(StringComparer.Ordinal);
        var activeCount = options.SigningKeys.Count(
            key => ValidateSigningKeyEntry(key, seenKids, requireActive, isDevelopment, failures));

        if (requireActive && activeCount == 0)
        {
            failures.Add("At least one SigningKey must have IsActiveSigningKey = true.");
        }
    }

    private static bool RequiresSigningKeys(
        IdentityJwtValidationOptions options,
        AccessTokenValidationMode effectiveMode)
    {
        var issuerUsesJwt = options is IdentityJwtOptions { AccessTokenFormat: AccessTokenFormat.Jwt };
        var needsValidationKeys = effectiveMode is AccessTokenValidationMode.JwtOnly or AccessTokenValidationMode.JwtOrOpaque;
        return !options.UseCustomKeyProviders && (issuerUsesJwt || needsValidationKeys);
    }

    private static bool ValidateSigningKeyEntry(
        JwtSigningKey? key,
        HashSet<string> seenKids,
        bool requireActive,
        bool isDevelopment,
        List<string> failures)
    {
        if (key == null)
        {
            failures.Add("SigningKeys cannot contain null entries.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(key.Kid))
        {
            failures.Add("Every SigningKey must specify a non-empty Kid.");
            return false;
        }

        if (!seenKids.Add(key.Kid))
        {
            failures.Add($"Duplicate SigningKey Kid '{key.Kid}' is not allowed.");
        }

        key.Validate(
            requirePrivateKey: requireActive && key.IsActiveSigningKey,
            isDevelopment,
            failures);
        return key.IsActiveSigningKey;
    }
}
