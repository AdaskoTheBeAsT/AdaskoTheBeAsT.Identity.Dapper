using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class EcdsaSigningKey : JwtSigningKey
{
    private const string NistP256Oid = "1.2.840.10045.3.1.7";
    private const string NistP384Oid = "1.3.132.0.34";
    private const string NistP521Oid = "1.3.132.0.35";

    public EcdsaSigningAlgorithm Algorithm { get; set; } = EcdsaSigningAlgorithm.ES384;

    public bool AllowDeprecatedAlgorithmForSigning { get; set; }

    public string? Pem { get; set; }

    public X509Certificate2? Certificate { get; set; }

    public override string AlgorithmName =>
        Algorithm switch
        {
#pragma warning disable CS0618 // Retained for retiring ES256 verification and explicit opt-in transition signing
            EcdsaSigningAlgorithm.ES256 => JwtAlgorithmNames.ES256,
#pragma warning restore CS0618
            EcdsaSigningAlgorithm.ES384 => JwtAlgorithmNames.ES384,
            EcdsaSigningAlgorithm.ES512 => JwtAlgorithmNames.ES512,
            _ => Algorithm.ToString(),
        };

    public override JwtMaterializedKey CreateSecurityKey(bool requirePrivateKey)
    {
        var (expectedKeySizeBits, expectedCurveOid, expectedCurveName) = ResolveCurveExpectation(Algorithm);

        if (requirePrivateKey && IsDeprecatedAlgorithm(Algorithm) && !AllowDeprecatedAlgorithmForSigning)
        {
            throw new InvalidOperationException(
                $"Active signing key '{Kid}' uses deprecated algorithm '{AlgorithmName}' (ECDSA P-256). " +
                "NIST deprecated ECDSA P-256 on December 30, 2026 (disallowed for signing after December 31, 2027). " +
                "Migrate to ML-DSA-65/ML-DSA-87 (FIPS 204) or ES384/ES512, or set AllowDeprecatedAlgorithmForSigning = true during transition.");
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

        var ecdsa = ImportEcdsa(hasPem, requirePrivateKey);
        try
        {
            ValidateKeySizeAndCurve(ecdsa, expectedKeySizeBits, expectedCurveOid, expectedCurveName);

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

    private static (int KeySizeBits, string CurveOid, string CurveName) ResolveCurveExpectation(EcdsaSigningAlgorithm algorithm) =>
        algorithm switch
        {
#pragma warning disable CS0618 // Retained for retiring ES256 verification and explicit opt-in transition signing
            EcdsaSigningAlgorithm.ES256 => (256, NistP256Oid, "NIST P-256"),
#pragma warning restore CS0618
            EcdsaSigningAlgorithm.ES384 => (384, NistP384Oid, "NIST P-384"),
            EcdsaSigningAlgorithm.ES512 => (521, NistP521Oid, "NIST P-521"),
            _ => throw new InvalidOperationException($"Unsupported ECDSA algorithm '{algorithm}'."),
        };

    private static bool IsDeprecatedAlgorithm(EcdsaSigningAlgorithm algorithm)
    {
#pragma warning disable CS0618 // Explicitly detects deprecated ES256 active signing
        return algorithm == EcdsaSigningAlgorithm.ES256;
#pragma warning restore CS0618
    }

    private void ValidateKeySizeAndCurve(
        ECDsa ecdsa,
        int expectedKeySizeBits,
        string expectedCurveOid,
        string expectedCurveName)
    {
        if (ecdsa.KeySize != expectedKeySizeBits)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"JWT key '{Kid}' using '{AlgorithmName}' requires a {expectedKeySizeBits}-bit EC curve."));
        }

        var publicParameters = ecdsa.ExportParameters(includePrivateParameters: false);
        if (!publicParameters.Curve.IsNamed ||
            !string.Equals(publicParameters.Curve.Oid?.Value, expectedCurveOid, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' requires the {expectedCurveName} curve (OID {expectedCurveOid}).");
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
