using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class HmacSigningKey : JwtSigningKey
{
    public HmacSigningAlgorithm Algorithm { get; set; } = HmacSigningAlgorithm.HS256;

    public string? SymmetricKey { get; set; }

    public byte[]? SymmetricKeyBytes { get; set; }

    public override string AlgorithmName =>
        Algorithm switch
        {
            HmacSigningAlgorithm.HS256 => JwtAlgorithmNames.HS256,
            HmacSigningAlgorithm.HS384 => JwtAlgorithmNames.HS384,
            HmacSigningAlgorithm.HS512 => JwtAlgorithmNames.HS512,
            _ => Algorithm.ToString(),
        };

    public override JwtMaterializedKey CreateSecurityKey(bool requirePrivateKey)
    {
        var keyBytes = ResolveKeyBytes();
        var minBytes = Algorithm switch
        {
            HmacSigningAlgorithm.HS256 => 32,
            HmacSigningAlgorithm.HS384 => 48,
            HmacSigningAlgorithm.HS512 => 64,
            _ => throw new InvalidOperationException($"Unsupported HMAC algorithm '{Algorithm}'."),
        };

        if (keyBytes.Length < minBytes)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"JWT key '{Kid}' using '{AlgorithmName}' requires at least {minBytes} UTF-8 bytes."));
        }

        var key = new SymmetricSecurityKey(keyBytes) { KeyId = Kid };
        return new JwtMaterializedKey(key, AlgorithmName);
    }

    public override void Validate(
        bool requirePrivateKey,
        bool isDevelopment,
        ICollection<string> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);

        if (!isDevelopment)
        {
            var rawBytes = TryGetRawKeyBytes();
            if (rawBytes is { Length: > 0 } && JwtKeyMaterialHelper.IsDemoKey(rawBytes))
            {
                failures.Add(
                    "The public demo signing key is only allowed in Development. Configure a private signing key.");
                return;
            }
        }

        base.Validate(requirePrivateKey, isDevelopment, failures);
    }

    private byte[] ResolveKeyBytes()
    {
        var hasString = !string.IsNullOrWhiteSpace(SymmetricKey);
        var hasBytes = SymmetricKeyBytes is { Length: > 0 };

        if (!hasString && !hasBytes)
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' requires SymmetricKey or SymmetricKeyBytes.");
        }

        if (hasString && hasBytes)
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' cannot specify both SymmetricKey and SymmetricKeyBytes.");
        }

        return hasBytes ? SymmetricKeyBytes! : Encoding.UTF8.GetBytes(SymmetricKey!);
    }

    private byte[]? TryGetRawKeyBytes()
    {
        if (SymmetricKeyBytes is { Length: > 0 })
        {
            return SymmetricKeyBytes;
        }

        return !string.IsNullOrWhiteSpace(SymmetricKey)
            ? Encoding.UTF8.GetBytes(SymmetricKey)
            : null;
    }
}
