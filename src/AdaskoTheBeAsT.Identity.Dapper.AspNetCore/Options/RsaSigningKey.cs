using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class RsaSigningKey : JwtSigningKey
{
    public RsaSigningAlgorithm Algorithm { get; set; } = RsaSigningAlgorithm.PS256;

    public string? Pem { get; set; }

    public X509Certificate2? Certificate { get; set; }

    public override string AlgorithmName =>
        Algorithm switch
        {
            RsaSigningAlgorithm.PS256 => JwtAlgorithmNames.PS256,
            RsaSigningAlgorithm.PS384 => JwtAlgorithmNames.PS384,
            RsaSigningAlgorithm.PS512 => JwtAlgorithmNames.PS512,
            RsaSigningAlgorithm.RS256 => JwtAlgorithmNames.RS256,
            RsaSigningAlgorithm.RS384 => JwtAlgorithmNames.RS384,
            RsaSigningAlgorithm.RS512 => JwtAlgorithmNames.RS512,
            _ => Algorithm.ToString(),
        };

    public override JwtMaterializedKey CreateSecurityKey(bool requirePrivateKey)
    {
        if (Algorithm is not (
            RsaSigningAlgorithm.PS256 or
            RsaSigningAlgorithm.PS384 or
            RsaSigningAlgorithm.PS512 or
            RsaSigningAlgorithm.RS256 or
            RsaSigningAlgorithm.RS384 or
            RsaSigningAlgorithm.RS512))
        {
            throw new InvalidOperationException($"Unsupported RSA algorithm '{Algorithm}'.");
        }

        var hasPem = !string.IsNullOrWhiteSpace(Pem);
        var hasCert = Certificate != null;
        if (!hasPem && !hasCert)
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' requires Pem or Certificate.");
        }

        if (hasPem && hasCert)
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' cannot specify both Pem and Certificate.");
        }

        var rsa = ImportRsa(hasPem, requirePrivateKey);
        try
        {
            if (rsa.KeySize < 2048)
            {
                throw new InvalidOperationException(
                    $"JWT key '{Kid}' using '{AlgorithmName}' requires at least a 2048-bit RSA key.");
            }

            if (requirePrivateKey && hasPem)
            {
                var parameters = rsa.ExportParameters(includePrivateParameters: true);
                if (parameters.D is not { Length: > 0 })
                {
                    throw new InvalidOperationException(
                        $"Active signing key '{Kid}' must contain private RSA key parameters.");
                }
            }

            // Use a key-scoped CryptoProviderFactory so IdentityModel does not cache disposed RSA handles globally.
            var securityKey = new RsaSecurityKey(rsa)
            {
                KeyId = Kid,
                CryptoProviderFactory = new CryptoProviderFactory(),
            };
            return new JwtMaterializedKey(securityKey, AlgorithmName, rsa);
        }
        catch
        {
            rsa.Dispose();
            throw;
        }
    }

    private RSA ImportRsa(
        bool hasPem,
        bool requirePrivateKey)
    {
        if (hasPem)
        {
            var fromPem = RSA.Create();
            try
            {
                fromPem.ImportFromPem(Pem);
                return fromPem;
            }
            catch
            {
                fromPem.Dispose();
                throw;
            }
        }

        var fromCert = requirePrivateKey
            ? Certificate!.GetRSAPrivateKey()
            : Certificate!.GetRSAPublicKey();
        if (fromCert == null)
        {
            throw new InvalidOperationException(
                requirePrivateKey
                    ? $"Active signing key '{Kid}' certificate does not contain an RSA private key."
                    : $"JWT key '{Kid}' certificate does not contain an RSA public key.");
        }

        return fromCert;
    }
}
