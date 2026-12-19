using System;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class CustomSigningKey : JwtSigningKey
{
    public string Algorithm { get; set; } = string.Empty;

    public SecurityKey? SecurityKey { get; set; }

    public Func<bool, JwtMaterializedKey>? KeyFactory { get; set; }

    public bool PostQuantum { get; set; }

    public override string AlgorithmName => Algorithm;

    public override bool IsPostQuantum => PostQuantum;

    public override JwtMaterializedKey CreateSecurityKey(bool requirePrivateKey)
    {
        if (string.IsNullOrWhiteSpace(Algorithm))
        {
            throw new InvalidOperationException(
                $"Custom JWT key '{Kid}' must specify a non-empty Algorithm.");
        }

        if (KeyFactory != null && SecurityKey != null)
        {
            throw new InvalidOperationException(
                $"Custom JWT key '{Kid}' cannot specify both SecurityKey and KeyFactory.");
        }

        if (KeyFactory != null)
        {
            var produced = KeyFactory(requirePrivateKey)
                ?? throw new InvalidOperationException(
                    $"Custom JWT key '{Kid}' KeyFactory returned null.");
            try
            {
                EnsureKeyIdMatches(produced.Key);
                return produced;
            }
            catch
            {
                produced.Dispose();
                throw;
            }
        }

        if (SecurityKey == null)
        {
            throw new InvalidOperationException(
                $"Custom JWT key '{Kid}' requires SecurityKey or KeyFactory.");
        }

        EnsureKeyIdMatches(SecurityKey);
        return new JwtMaterializedKey(SecurityKey, Algorithm);
    }

    private void EnsureKeyIdMatches(SecurityKey key)
    {
        if (string.IsNullOrWhiteSpace(key.KeyId))
        {
            key.KeyId = Kid;
            return;
        }

        if (!string.Equals(key.KeyId, Kid, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Custom JWT key '{Kid}' resolved a SecurityKey with mismatched KeyId '{key.KeyId}'.");
        }
    }
}
