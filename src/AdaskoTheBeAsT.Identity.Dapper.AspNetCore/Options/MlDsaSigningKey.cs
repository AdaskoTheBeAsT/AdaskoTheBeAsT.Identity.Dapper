using System;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class MlDsaSigningKey : JwtSigningKey
{
    private const string UnsupportedPlatformMessage =
        "ML-DSA (FIPS 204 / RFC 9964) is not supported by the underlying operating system cryptography library. " +
        "Linux requires OpenSSL 3.5 or newer, Windows requires a PQC-enabled Windows CNG build, and macOS is not currently supported by .NET.";

    public MlDsaSigningAlgorithm Algorithm { get; set; } = MlDsaSigningAlgorithm.MLDsa65;

    public string? Pem { get; set; }

    public byte[]? PrivateSeed { get; set; }

    public string? PrivateSeedBase64Url { get; set; }

    public byte[]? PublicKey { get; set; }

    public string? PublicKeyBase64Url { get; set; }

    public string? JwkJson { get; set; }

    public JsonWebKey? Jwk { get; set; }

    public X509Certificate2? Certificate { get; set; }

    public override string AlgorithmName =>
        Algorithm switch
        {
            MlDsaSigningAlgorithm.MLDsa44 => JwtAlgorithmNames.MLDsa44,
            MlDsaSigningAlgorithm.MLDsa65 => JwtAlgorithmNames.MLDsa65,
            MlDsaSigningAlgorithm.MLDsa87 => JwtAlgorithmNames.MLDsa87,
            _ => Algorithm.ToString(),
        };

    public override bool IsPostQuantum => true;

    public override JwtMaterializedKey CreateSecurityKey(bool requirePrivateKey)
    {
#if !NET11_0_OR_GREATER
#pragma warning disable SYSLIB5006 // MLDsa is experimental in .NET 10 and stabilized in .NET 11
#endif
        if (!MLDsa.IsSupported)
        {
            throw new PlatformNotSupportedException(UnsupportedPlatformMessage);
        }

        var expectedAlgorithm = ResolveMLDsaAlgorithm(Algorithm);
        EnsureSingleKeyMaterialSource();

        var mlDsa = ImportKeyMaterial(expectedAlgorithm, requirePrivateKey);
        MlDsaSecurityKey? securityKey = null;
        try
        {
            if (mlDsa.Algorithm != expectedAlgorithm)
            {
                throw new InvalidOperationException(
                    $"JWT key '{Kid}' declares '{AlgorithmName}', but the supplied key material uses '{mlDsa.Algorithm.Name}'.");
            }

            // Use a key-scoped CryptoProviderFactory so IdentityModel does not cache disposed ML-DSA handles globally.
            securityKey = new MlDsaSecurityKey(mlDsa)
            {
                KeyId = Kid,
                CryptoProviderFactory = new CryptoProviderFactory(),
            };
            if (requirePrivateKey && securityKey.PrivateKeyStatus != PrivateKeyStatus.Exists)
            {
                throw new InvalidOperationException(
                    $"Active signing key '{Kid}' using '{AlgorithmName}' must contain private ML-DSA key material.");
            }

            return new JwtMaterializedKey(securityKey, AlgorithmName, mlDsa, securityKey);
        }
        catch
        {
            securityKey?.Dispose();
            mlDsa.Dispose();
            throw;
        }
#if !NET11_0_OR_GREATER
#pragma warning restore SYSLIB5006
#endif
    }

#if !NET11_0_OR_GREATER
#pragma warning disable SYSLIB5006
#endif
    private static MLDsaAlgorithm ResolveMLDsaAlgorithm(MlDsaSigningAlgorithm algorithm) =>
        algorithm switch
        {
            MlDsaSigningAlgorithm.MLDsa44 => MLDsaAlgorithm.MLDsa44,
            MlDsaSigningAlgorithm.MLDsa65 => MLDsaAlgorithm.MLDsa65,
            MlDsaSigningAlgorithm.MLDsa87 => MLDsaAlgorithm.MLDsa87,
            _ => throw new InvalidOperationException($"Unsupported ML-DSA algorithm '{algorithm}'."),
        };

    private static byte[] DecodeBase64Url(
        string value,
        string fieldName,
        string kid)
    {
        try
        {
            return Base64Url.DecodeFromChars(value.Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException(
                $"JWT key '{kid}' has invalid base64url encoding in {fieldName}.",
                ex);
        }
    }

    private void EnsureSingleKeyMaterialSource()
    {
        var count = CountConfiguredSources();
        if (count == 0)
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' requires Pem, PrivateSeed, PrivateSeedBase64Url, PublicKey, PublicKeyBase64Url, Jwk, JwkJson, or Certificate.");
        }

        if (count > 1)
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' must specify exactly one key material source.");
        }
    }

    private int CountConfiguredSources()
    {
        var count = 0;
        if (!string.IsNullOrWhiteSpace(Pem))
        {
            count++;
        }

        if (PrivateSeed is { Length: > 0 } || !string.IsNullOrWhiteSpace(PrivateSeedBase64Url))
        {
            if (PrivateSeed is { Length: > 0 } && !string.IsNullOrWhiteSpace(PrivateSeedBase64Url))
            {
                throw new InvalidOperationException(
                    $"JWT key '{Kid}' cannot specify both PrivateSeed and PrivateSeedBase64Url.");
            }

            count++;
        }

        if (PublicKey is { Length: > 0 } || !string.IsNullOrWhiteSpace(PublicKeyBase64Url))
        {
            if (PublicKey is { Length: > 0 } && !string.IsNullOrWhiteSpace(PublicKeyBase64Url))
            {
                throw new InvalidOperationException(
                    $"JWT key '{Kid}' cannot specify both PublicKey and PublicKeyBase64Url.");
            }

            count++;
        }

        if (Jwk != null || !string.IsNullOrWhiteSpace(JwkJson))
        {
            if (Jwk != null && !string.IsNullOrWhiteSpace(JwkJson))
            {
                throw new InvalidOperationException(
                    $"JWT key '{Kid}' cannot specify both Jwk and JwkJson.");
            }

            count++;
        }

        if (Certificate != null)
        {
            count++;
        }

        return count;
    }

    private MLDsa ImportKeyMaterial(
        MLDsaAlgorithm expectedAlgorithm,
        bool requirePrivateKey)
    {
        if (!string.IsNullOrWhiteSpace(Pem))
        {
            return MLDsa.ImportFromPem(Pem);
        }

        if (PrivateSeed is { Length: > 0 } || !string.IsNullOrWhiteSpace(PrivateSeedBase64Url))
        {
            return ImportFromSeed(expectedAlgorithm);
        }

        if (PublicKey is { Length: > 0 } || !string.IsNullOrWhiteSpace(PublicKeyBase64Url))
        {
            return ImportFromPublicKey(expectedAlgorithm, requirePrivateKey);
        }

        if (Jwk != null || !string.IsNullOrWhiteSpace(JwkJson))
        {
            return ImportFromJwk(expectedAlgorithm, requirePrivateKey);
        }

        return ImportFromCertificate(requirePrivateKey);
    }

    private MLDsa ImportFromSeed(MLDsaAlgorithm expectedAlgorithm)
    {
        var seed = PrivateSeed ?? DecodeBase64Url(PrivateSeedBase64Url!, nameof(PrivateSeedBase64Url), Kid);
        if (seed.Length != expectedAlgorithm.PrivateSeedSizeInBytes)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"JWT key '{Kid}' using '{AlgorithmName}' requires a {expectedAlgorithm.PrivateSeedSizeInBytes}-byte ML-DSA private seed."));
        }

        return MLDsa.ImportMLDsaPrivateSeed(expectedAlgorithm, seed);
    }

    private MLDsa ImportFromPublicKey(
        MLDsaAlgorithm expectedAlgorithm,
        bool requirePrivateKey)
    {
        if (requirePrivateKey)
        {
            throw new InvalidOperationException(
                $"Active signing key '{Kid}' using '{AlgorithmName}' cannot be configured with only a public key.");
        }

        var pub = PublicKey ?? DecodeBase64Url(PublicKeyBase64Url!, nameof(PublicKeyBase64Url), Kid);
        if (pub.Length != expectedAlgorithm.PublicKeySizeInBytes)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"JWT key '{Kid}' using '{AlgorithmName}' requires a {expectedAlgorithm.PublicKeySizeInBytes}-byte ML-DSA public key."));
        }

        return MLDsa.ImportMLDsaPublicKey(expectedAlgorithm, pub);
    }

    private MLDsa ImportFromJwk(
        MLDsaAlgorithm expectedAlgorithm,
        bool requirePrivateKey)
    {
        var jwk = Jwk ?? JsonWebKey.Create(JwkJson!);
        if (!string.Equals(jwk.Kty, JsonWebAlgorithmsKeyTypes.Akp, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' requires an RFC 9964 JWK with kty '{JsonWebAlgorithmsKeyTypes.Akp}'.");
        }

        if (!string.IsNullOrWhiteSpace(jwk.Alg) &&
            !string.Equals(jwk.Alg, AlgorithmName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' declares '{AlgorithmName}', but the supplied JWK declares alg '{jwk.Alg}'.");
        }

        if (!string.IsNullOrWhiteSpace(jwk.Priv))
        {
            return ImportPrivateJwk(expectedAlgorithm, jwk);
        }

        if (requirePrivateKey)
        {
            throw new InvalidOperationException(
                $"Active signing key '{Kid}' using '{AlgorithmName}' requires JWK 'priv' parameter.");
        }

        return ImportPublicJwk(expectedAlgorithm, jwk);
    }

    private MLDsa ImportPrivateJwk(
        MLDsaAlgorithm expectedAlgorithm,
        JsonWebKey jwk)
    {
        var privBytes = DecodeBase64Url(jwk.Priv!, "Jwk.priv", Kid);
        MLDsa imported;
        if (privBytes.Length == expectedAlgorithm.PrivateSeedSizeInBytes)
        {
            imported = MLDsa.ImportMLDsaPrivateSeed(expectedAlgorithm, privBytes);
        }
        else if (privBytes.Length == expectedAlgorithm.PrivateKeySizeInBytes)
        {
            imported = MLDsa.ImportMLDsaPrivateKey(expectedAlgorithm, privBytes);
        }
        else
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' has an invalid JWK 'priv' length.");
        }

        if (!string.IsNullOrWhiteSpace(jwk.Pub))
        {
            try
            {
                var expectedPub = DecodeBase64Url(jwk.Pub, "Jwk.pub", Kid);
                var derivedPub = imported.ExportMLDsaPublicKey();
                if (!CryptographicOperations.FixedTimeEquals(expectedPub, derivedPub))
                {
                    throw new InvalidOperationException(
                        $"JWT key '{Kid}' JWK 'pub' does not match the public key derived from 'priv'.");
                }
            }
            catch
            {
                imported.Dispose();
                throw;
            }
        }

        return imported;
    }

    private MLDsa ImportPublicJwk(
        MLDsaAlgorithm expectedAlgorithm,
        JsonWebKey jwk)
    {
        if (string.IsNullOrWhiteSpace(jwk.Pub))
        {
            throw new InvalidOperationException(
                $"JWT key '{Kid}' using '{AlgorithmName}' requires JWK 'pub' parameter.");
        }

        var pubBytes = DecodeBase64Url(jwk.Pub, "Jwk.pub", Kid);
        if (pubBytes.Length != expectedAlgorithm.PublicKeySizeInBytes)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"JWT key '{Kid}' using '{AlgorithmName}' requires a {expectedAlgorithm.PublicKeySizeInBytes}-byte JWK 'pub' parameter."));
        }

        return MLDsa.ImportMLDsaPublicKey(expectedAlgorithm, pubBytes);
    }

    private MLDsa ImportFromCertificate(bool requirePrivateKey)
    {
        var cert = Certificate!;
        var key = requirePrivateKey ? cert.GetMLDsaPrivateKey() : cert.GetMLDsaPublicKey();
        if (key == null)
        {
            throw new InvalidOperationException(
                requirePrivateKey
                    ? $"Active signing key '{Kid}' certificate does not contain an ML-DSA private key."
                    : $"JWT key '{Kid}' certificate does not contain an ML-DSA public key.");
        }

        return key;
    }

#if !NET11_0_OR_GREATER
#pragma warning restore SYSLIB5006
#endif
}
