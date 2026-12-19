using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using Microsoft.Extensions.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;

public sealed class HmacTokenSecretHasher : ITokenSecretHasher
{
    private const string UnkeyedSha256KeyId = "__unkeyed_sha256__";

    private readonly string _activeVersionedKeyId;
    private readonly TokenSecretHashAlgorithm _activeAlgorithm;
    private readonly byte[]? _activeKeyBytes;
    private readonly int _activeMinKeyBytes;
    private readonly int _defaultOpaqueTokenByteCount;
    private readonly Dictionary<string, ConfiguredHashKey> _keysByVersionedId;
    private readonly Dictionary<string, ConfiguredHashKey> _keysByLogicalId;
    private readonly bool _allowUnkeyedFallback;

    public HmacTokenSecretHasher(IOptions<IdentityJwtValidationOptions> options)
        : this(ExtractOptions(options))
    {
    }

    public HmacTokenSecretHasher(IdentityJwtValidationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var activeLogicalKeyId = string.IsNullOrWhiteSpace(options.TokenHashKeyId) ? "default" : options.TokenHashKeyId;
        _activeAlgorithm = options.TokenHashAlgorithm;
        _activeVersionedKeyId = FormatVersionedKeyId(_activeAlgorithm, activeLogicalKeyId);
        _activeMinKeyBytes = IdentityJwtValidationOptionsValidator.GetMinimumHashKeyBytes(_activeAlgorithm);
        _defaultOpaqueTokenByteCount = options.OpaqueTokenByteCount >= 16 ? options.OpaqueTokenByteCount : 32;
        _allowUnkeyedFallback = options.AllowUnkeyedSha256InDevelopment;
        _keysByVersionedId = new Dictionary<string, ConfiguredHashKey>(StringComparer.Ordinal);
        _keysByLogicalId = new Dictionary<string, ConfiguredHashKey>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(options.TokenHashKey))
        {
            _activeKeyBytes = Encoding.UTF8.GetBytes(options.TokenHashKey);
            var activeEntry = new ConfiguredHashKey(
                activeLogicalKeyId,
                _activeVersionedKeyId,
                _activeAlgorithm,
                _activeKeyBytes);
            _keysByVersionedId[_activeVersionedKeyId] = activeEntry;
            _keysByLogicalId[activeLogicalKeyId] = activeEntry;
        }

        foreach (var prev in options.PreviousTokenHashKeys.Where(
                     prev => !string.IsNullOrWhiteSpace(prev.KeyId) && !string.IsNullOrWhiteSpace(prev.Key)))
        {
            var versionedId = FormatVersionedKeyId(prev.Algorithm, prev.KeyId);
            var entry = new ConfiguredHashKey(
                prev.KeyId,
                versionedId,
                prev.Algorithm,
                Encoding.UTF8.GetBytes(prev.Key));
            _keysByVersionedId[versionedId] = entry;
            _keysByLogicalId[prev.KeyId] = entry;
        }
    }

    public static string FormatVersionedKeyId(
        TokenSecretHashAlgorithm algorithm,
        string logicalKeyId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalKeyId);
        return string.Concat(GetAlgorithmPrefix(algorithm), ":", logicalKeyId);
    }

    public string GenerateOpaqueToken(int? byteCount = null)
    {
        var count = byteCount ?? _defaultOpaqueTokenByteCount;
        if (count < 16)
        {
            throw new ArgumentOutOfRangeException(nameof(byteCount), "Opaque tokens require at least 16 random bytes.");
        }

        var bytes = RandomNumberGenerator.GetBytes(count);
        return Base64Url.EncodeToString(bytes);
    }

    public string GenerateSixDigitCode()
    {
        var value = RandomNumberGenerator.GetInt32(0, 1_000_000);
        return value.ToString("D6", CultureInfo.InvariantCulture);
    }

    public HashedSecret HashToken(string rawToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        var tokenBytes = Encoding.UTF8.GetBytes(rawToken);
        if (_activeKeyBytes is { Length: var len } && len >= _activeMinKeyBytes)
        {
            var digest = ComputeHmac(_activeAlgorithm, _activeKeyBytes, tokenBytes);
            return new HashedSecret(Convert.ToHexString(digest), _activeVersionedKeyId);
        }

        if (_allowUnkeyedFallback && _activeAlgorithm == TokenSecretHashAlgorithm.HmacSha256)
        {
            var digest = SHA256.HashData(tokenBytes);
            return new HashedSecret(Convert.ToHexString(digest), UnkeyedSha256KeyId);
        }

        throw new InvalidOperationException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"IdentityJwtOptions.TokenHashKey must contain at least {_activeMinKeyBytes} UTF-8 bytes for {_activeAlgorithm}."));
    }

    public IReadOnlyList<HashedSecret> ComputeCandidateTokenHashes(string rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return [];
        }

        var tokenBytes = Encoding.UTF8.GetBytes(rawToken);
        var list = new List<HashedSecret>(_keysByVersionedId.Count + 1);

        if (_activeKeyBytes is { Length: var len } && len >= _activeMinKeyBytes)
        {
            var activeDigest = ComputeHmac(_activeAlgorithm, _activeKeyBytes, tokenBytes);
            list.Add(new HashedSecret(Convert.ToHexString(activeDigest), _activeVersionedKeyId));
        }

        foreach (var entry in _keysByVersionedId.Values.Where(
                     entry => !string.Equals(entry.VersionedKeyId, _activeVersionedKeyId, StringComparison.Ordinal)))
        {
            var prevDigest = ComputeHmac(entry.Algorithm, entry.KeyBytes, tokenBytes);
            list.Add(new HashedSecret(Convert.ToHexString(prevDigest), entry.VersionedKeyId));
        }

        if (_allowUnkeyedFallback)
        {
            var shaDigest = SHA256.HashData(tokenBytes);
            list.Add(new HashedSecret(Convert.ToHexString(shaDigest), UnkeyedSha256KeyId));
        }

        return list;
    }

    public bool VerifyToken(
        string rawToken,
        string expectedHashHex,
        string keyId)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || string.IsNullOrWhiteSpace(expectedHashHex))
        {
            return false;
        }

        return VerifyPayload(Encoding.UTF8.GetBytes(rawToken), expectedHashHex, keyId, allowUnkeyed: _allowUnkeyedFallback);
    }

    public HashedSecret HashScopedCode(
        string scope,
        string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        if (_activeKeyBytes is not { Length: var len } || len < _activeMinKeyBytes)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"IdentityJwtOptions.TokenHashKey (>= {_activeMinKeyBytes} UTF-8 bytes) is required to hash short OTP codes with {_activeAlgorithm}."));
        }

        var payload = BuildLengthPrefixedPayload(scope, code);
        var digest = ComputeHmac(_activeAlgorithm, _activeKeyBytes, payload);
        return new HashedSecret(Convert.ToHexString(digest), _activeVersionedKeyId);
    }

    public bool VerifyScopedCode(
        string scope,
        string code,
        string expectedHashHex,
        string keyId)
    {
        if (string.IsNullOrWhiteSpace(scope) ||
            string.IsNullOrWhiteSpace(code) ||
            string.IsNullOrWhiteSpace(expectedHashHex))
        {
            return false;
        }

        var payload = BuildLengthPrefixedPayload(scope, code);
        return VerifyPayload(payload, expectedHashHex, keyId, allowUnkeyed: false);
    }

    private static IdentityJwtValidationOptions ExtractOptions(IOptions<IdentityJwtValidationOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Value;
    }

    private static string GetAlgorithmPrefix(TokenSecretHashAlgorithm algorithm) =>
        algorithm switch
        {
            TokenSecretHashAlgorithm.HmacSha256 => "hmac-sha256",
            TokenSecretHashAlgorithm.HmacSha384 => "hmac-sha384",
            TokenSecretHashAlgorithm.HmacSha512 => "hmac-sha512",
            TokenSecretHashAlgorithm.HmacSha3_256 => "hmac-sha3-256",
            TokenSecretHashAlgorithm.HmacSha3_384 => "hmac-sha3-384",
            TokenSecretHashAlgorithm.HmacSha3_512 => "hmac-sha3-512",
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unsupported token secret hash algorithm."),
        };

    private static bool TryParseAlgorithmPrefix(
        string prefix,
        out TokenSecretHashAlgorithm algorithm)
    {
        switch (prefix)
        {
            case "hmac-sha256":
                algorithm = TokenSecretHashAlgorithm.HmacSha256;
                return true;
            case "hmac-sha384":
                algorithm = TokenSecretHashAlgorithm.HmacSha384;
                return true;
            case "hmac-sha512":
                algorithm = TokenSecretHashAlgorithm.HmacSha512;
                return true;
            case "hmac-sha3-256":
                algorithm = TokenSecretHashAlgorithm.HmacSha3_256;
                return true;
            case "hmac-sha3-384":
                algorithm = TokenSecretHashAlgorithm.HmacSha3_384;
                return true;
            case "hmac-sha3-512":
                algorithm = TokenSecretHashAlgorithm.HmacSha3_512;
                return true;
            default:
                algorithm = default;
                return false;
        }
    }

    private static byte[] ComputeHmac(
        TokenSecretHashAlgorithm algorithm,
        byte[] key,
        byte[] payload) =>
        algorithm switch
        {
            TokenSecretHashAlgorithm.HmacSha256 => HMACSHA256.HashData(key, payload),
            TokenSecretHashAlgorithm.HmacSha384 => HMACSHA384.HashData(key, payload),
            TokenSecretHashAlgorithm.HmacSha512 => HMACSHA512.HashData(key, payload),
            TokenSecretHashAlgorithm.HmacSha3_256 => HMACSHA3_256.HashData(key, payload),
            TokenSecretHashAlgorithm.HmacSha3_384 => HMACSHA3_384.HashData(key, payload),
            TokenSecretHashAlgorithm.HmacSha3_512 => HMACSHA3_512.HashData(key, payload),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unsupported token secret hash algorithm."),
        };

    private static byte[] BuildLengthPrefixedPayload(
        string scope,
        string code)
    {
        var formatted = string.Create(
            CultureInfo.InvariantCulture,
            $"{scope.Length}:{scope}|{code.Length}:{code}");
        return Encoding.UTF8.GetBytes(formatted);
    }

    private bool VerifyPayload(
        byte[] payload,
        string expectedHashHex,
        string keyId,
        bool allowUnkeyed)
    {
        byte[] expectedBytes;
        try
        {
            expectedBytes = Convert.FromHexString(expectedHashHex);
        }
        catch (FormatException)
        {
            return false;
        }

        byte[] candidateBytes;
        if (allowUnkeyed && string.Equals(keyId, UnkeyedSha256KeyId, StringComparison.Ordinal))
        {
            candidateBytes = SHA256.HashData(payload);
        }
        else if (TryResolveVerificationKey(keyId, out var keyEntry))
        {
            candidateBytes = ComputeHmac(keyEntry.Algorithm, keyEntry.KeyBytes, payload);
        }
        else
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(candidateBytes, expectedBytes);
    }

    private bool TryResolveVerificationKey(
        string storedKeyId,
        out ConfiguredHashKey keyEntry)
    {
        if (string.IsNullOrWhiteSpace(storedKeyId))
        {
            keyEntry = default;
            return false;
        }

        if (_keysByVersionedId.TryGetValue(storedKeyId, out keyEntry))
        {
            return true;
        }

        var separatorIndex = storedKeyId.IndexOf(':', StringComparison.Ordinal);
        if (separatorIndex > 0 && TryParseAlgorithmPrefix(storedKeyId[..separatorIndex], out _))
        {
            // Explicit algorithm-prefixed key ID did not match any configured (algorithm, keyId) pair.
            keyEntry = default;
            return false;
        }

        // Legacy bare key IDs (from 5.x records without an algorithm prefix) resolve directly by logical ID.
        return _keysByLogicalId.TryGetValue(storedKeyId, out keyEntry);
    }

    private readonly record struct ConfiguredHashKey(
        string LogicalKeyId,
        string VersionedKeyId,
        TokenSecretHashAlgorithm Algorithm,
        byte[] KeyBytes);
}
