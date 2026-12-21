using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class EcdsaSigningKey : JwtSigningKey
{
    public EcdsaSigningAlgorithm Algorithm { get; set; } = EcdsaSigningAlgorithm.ES256;

    public string? Pem { get; set; }

    public X509Certificate2? Certificate { get; set; }

    public override string AlgorithmName =>
        Algorithm switch
        {
            EcdsaSigningAlgorithm.ES256 => JwtAlgorithmNames.ES256,
            EcdsaSigningAlgorithm.ES384 => JwtAlgorithmNames.ES384,
            _ => Algorithm.ToString(),
        };

    public override JwtMaterializedKey CreateSecurityKey(bool requirePrivateKey)
    {
        var expectedKeySizeBits = Algorithm switch
        {
            EcdsaSigningAlgorithm.ES256 => 256,
            EcdsaSigningAlgorithm.ES384 => 384,
            _ => throw new InvalidOperationException($"Unsupported ECDSA algorithm '{Algorithm}'."),
        };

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

        var ecdsa = ImportEcdsa(hasPem, requirePrivateKey);
        try
        {
            if (ecdsa.KeySize != expectedKeySizeBits)
            {
                throw new InvalidOperationException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"JWT key '{Kid}' using '{AlgorithmName}' requires a {expectedKeySizeBits}-bit EC curve."));
            }

            if (requirePrivateKey && hasPem)
            {
                var parameters = ecdsa.ExportParameters(includePrivateParameters: true);
                if (parameters.D is not { Length: > 0 })
                {
                    throw new InvalidOperationException(
                        $"Active signing key '{Kid}' must contain private EC key parameters.");
                }
            }

            // Use a key-scoped CryptoProviderFactory so IdentityModel does not cache disposed ECDsa handles globally.
            var securityKey = new ECDsaSecurityKey(ecdsa)
            {
                KeyId = Kid,
                CryptoProviderFactory = new CryptoProviderFactory(),
            };
            return new JwtMaterializedKey(securityKey, AlgorithmName, ecdsa);
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }

    private ECDsa ImportEcdsa(
        bool hasPem,
        bool requirePrivateKey)
    {
        if (hasPem)
        {
            var fromPem = ECDsa.Create();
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
            ? Certificate!.GetECDsaPrivateKey()
            : Certificate!.GetECDsaPublicKey();
        if (fromCert == null)
        {
            throw new InvalidOperationException(
                requirePrivateKey
                    ? $"Active signing key '{Kid}' certificate does not contain an ECDSA private key."
                    : $"JWT key '{Kid}' certificate does not contain an ECDSA public key.");
        }

        return fromCert;
    }
}
