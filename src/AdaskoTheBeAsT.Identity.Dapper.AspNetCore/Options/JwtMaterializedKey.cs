using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class JwtMaterializedKey : IDisposable
{
    private readonly IDisposable? _secondaryOwnedResource;
    private bool _disposed;

    public JwtMaterializedKey(
        SecurityKey key,
        string algorithmName,
        IDisposable? ownedResource = null,
        IDisposable? secondaryOwnedResource = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(algorithmName);

        Key = key;
        AlgorithmName = algorithmName;
        OwnedResource = ownedResource;
        _secondaryOwnedResource = secondaryOwnedResource;
    }

    public SecurityKey Key { get; }

    public string AlgorithmName { get; }

    public IDisposable? OwnedResource { get; }

    [SuppressMessage(
        "IDisposableAnalyzers.Correctness",
        "IDISP007:Don't dispose injected",
        Justification = "JwtMaterializedKey explicitly takes ownership of cryptographic resources created by JwtSigningKey.CreateSecurityKey.")]
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _secondaryOwnedResource?.Dispose();
        OwnedResource?.Dispose();
    }
}
