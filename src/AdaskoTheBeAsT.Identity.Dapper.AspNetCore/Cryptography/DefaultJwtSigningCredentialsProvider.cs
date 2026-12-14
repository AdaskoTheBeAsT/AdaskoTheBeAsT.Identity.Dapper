using System;
using System.Collections.Generic;
using System.Linq;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;

public sealed class DefaultJwtSigningCredentialsProvider : IJwtSigningCredentialsProvider, IDisposable
{
    private readonly SigningCredentials? _signingCredentials;
    private readonly List<IDisposable> _ownedResources = new();
    private bool _disposed;

    public DefaultJwtSigningCredentialsProvider(IOptions<IdentityJwtOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var value = options.Value;
        var active = value.SigningKeys.FirstOrDefault(k => k.IsActiveSigningKey);
        if (active == null)
        {
            if (value.AccessTokenFormat == AccessTokenFormat.Opaque || value.UseCustomKeyProviders)
            {
                return;
            }

            throw new InvalidOperationException("No active JwtSigningKey is configured.");
        }

        var materialized = active.CreateSecurityKey(requirePrivateKey: true);
        _ownedResources.Add(materialized);

        var cryptoProviderFactory = new CryptoProviderFactory();
        materialized.Key.CryptoProviderFactory = cryptoProviderFactory;
        _signingCredentials = new SigningCredentials(
            materialized.Key,
            materialized.AlgorithmName)
        {
            CryptoProviderFactory = cryptoProviderFactory,
        };
    }

    public SigningCredentials GetSigningCredentials()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _signingCredentials
            ?? throw new InvalidOperationException("No active JwtSigningKey is configured.");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var resource in _ownedResources)
        {
            resource.Dispose();
        }

        _ownedResources.Clear();
    }
}
