using System;
using System.Collections.Generic;
using System.Linq;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;

public sealed class DefaultJwtValidationKeysProvider : IJwtValidationKeysProvider, IDisposable
{
    private readonly JwtValidationKeyEntry[] _entries;
    private readonly SecurityKey[] _keys;
    private readonly string[] _algorithms;
    private readonly Dictionary<string, JwtValidationKeyEntry> _byKid;
    private readonly List<IDisposable> _ownedResources = new();
    private bool _disposed;

    public DefaultJwtValidationKeysProvider(IOptions<IdentityJwtValidationOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var value = options.Value;
        var descriptors = value.SigningKeys;
        if (descriptors.Count == 0)
        {
            var effectiveMode = IdentityJwtValidationOptionsValidator.ResolveEffectiveValidationMode(value);
            if (effectiveMode == AccessTokenValidationMode.OpaqueOnly || value.UseCustomKeyProviders)
            {
                _entries = [];
                _keys = [];
                _algorithms = [];
                _byKid = new Dictionary<string, JwtValidationKeyEntry>(StringComparer.Ordinal);
                return;
            }

            throw new InvalidOperationException("At least one JwtSigningKey must be configured.");
        }

        var cryptoProviderFactory = new CryptoProviderFactory();
        var entries = new List<JwtValidationKeyEntry>(descriptors.Count);
        var keys = new List<SecurityKey>(descriptors.Count);
        var algorithms = new HashSet<string>(StringComparer.Ordinal);
        var byKid = new Dictionary<string, JwtValidationKeyEntry>(StringComparer.Ordinal);

        try
        {
            foreach (var descriptor in descriptors)
            {
                var materialized = descriptor.CreateSecurityKey(requirePrivateKey: false);
                _ownedResources.Add(materialized);
                materialized.Key.CryptoProviderFactory = cryptoProviderFactory;

                var entry = new JwtValidationKeyEntry(
                    descriptor.Kid,
                    materialized.Key,
                    materialized.AlgorithmName,
                    descriptor.IsPostQuantum);

                entries.Add(entry);
                keys.Add(materialized.Key);
                algorithms.Add(materialized.AlgorithmName);
                byKid[descriptor.Kid] = entry;
            }
        }
        catch
        {
            DisposeOwnedResources();
            throw;
        }

        _entries = entries.ToArray();
        _keys = keys.ToArray();
        _algorithms = algorithms.ToArray();
        _byKid = byKid;
    }

    public IReadOnlyList<SecurityKey> GetValidationKeys()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _keys;
    }

    public IReadOnlyList<string> GetValidAlgorithms()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _algorithms;
    }

    public IReadOnlyList<JwtValidationKeyEntry> GetValidationKeyEntries()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _entries;
    }

    public IEnumerable<SecurityKey> ResolveValidationKeys(
        string? kid,
        string? algorithm)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(algorithm))
        {
            return [];
        }

        if (!string.IsNullOrWhiteSpace(kid))
        {
            if (_byKid.TryGetValue(kid, out var matched) &&
                string.Equals(matched.Algorithm, algorithm, StringComparison.Ordinal))
            {
                return [matched.Key];
            }

            return [];
        }

        return _entries
            .Where(entry => string.Equals(entry.Algorithm, algorithm, StringComparison.Ordinal))
            .Select(entry => entry.Key)
            .ToArray();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeOwnedResources();
    }

    private void DisposeOwnedResources()
    {
        foreach (var resource in _ownedResources)
        {
            resource.Dispose();
        }

        _ownedResources.Clear();
    }
}
