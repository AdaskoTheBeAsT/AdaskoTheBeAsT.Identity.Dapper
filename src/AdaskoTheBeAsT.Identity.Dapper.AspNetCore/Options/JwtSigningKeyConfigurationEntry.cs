using System;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class JwtSigningKeyConfigurationEntry
{
    public string Kid { get; set; } = "default";

    public string? Type { get; set; }

    public string Algorithm { get; set; } = JwtAlgorithmNames.ES384;

    public bool IsActiveSigningKey { get; set; } = true;

    public bool AllowDeprecatedAlgorithmForSigning { get; set; }

    public string? Pem { get; set; }

    public string? SymmetricKey { get; set; }

    public string? PrivateSeedBase64Url { get; set; }

    public string? PublicKeyBase64Url { get; set; }

    public string? JwkJson { get; set; }

    public JwtSigningKey ToSigningKey()
    {
        var normalizedAlg = NormalizeAlgorithm(Algorithm);
        return normalizedAlg switch
        {
            JwtAlgorithmNames.MLDsa44 => CreateMlDsa(MlDsaSigningAlgorithm.MLDsa44),
            JwtAlgorithmNames.MLDsa65 => CreateMlDsa(MlDsaSigningAlgorithm.MLDsa65),
            JwtAlgorithmNames.MLDsa87 => CreateMlDsa(MlDsaSigningAlgorithm.MLDsa87),
#pragma warning disable CS0618 // Retained for retiring ES256 verification and explicit opt-in transition signing
            JwtAlgorithmNames.ES256 => CreateEcdsa(EcdsaSigningAlgorithm.ES256),
#pragma warning restore CS0618
            JwtAlgorithmNames.ES384 => CreateEcdsa(EcdsaSigningAlgorithm.ES384),
            JwtAlgorithmNames.ES512 => CreateEcdsa(EcdsaSigningAlgorithm.ES512),
            JwtAlgorithmNames.PS256 => CreateRsa(RsaSigningAlgorithm.PS256),
            JwtAlgorithmNames.PS384 => CreateRsa(RsaSigningAlgorithm.PS384),
            JwtAlgorithmNames.PS512 => CreateRsa(RsaSigningAlgorithm.PS512),
            JwtAlgorithmNames.RS256 => CreateRsa(RsaSigningAlgorithm.RS256),
            JwtAlgorithmNames.RS384 => CreateRsa(RsaSigningAlgorithm.RS384),
            JwtAlgorithmNames.RS512 => CreateRsa(RsaSigningAlgorithm.RS512),
            JwtAlgorithmNames.HS256 => CreateHmac(HmacSigningAlgorithm.HS256),
            JwtAlgorithmNames.HS384 => CreateHmac(HmacSigningAlgorithm.HS384),
            JwtAlgorithmNames.HS512 => CreateHmac(HmacSigningAlgorithm.HS512),
            _ => throw new InvalidOperationException(
                $"Unsupported JWT signing key algorithm '{Algorithm}' for key '{Kid}'."),
        };
    }

    private static string NormalizeAlgorithm(string? algorithm)
    {
        if (string.IsNullOrWhiteSpace(algorithm))
        {
            return string.Empty;
        }

        var trimmed = algorithm.Trim();
        if (trimmed.Equals("MLDsa44", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(JwtAlgorithmNames.MLDsa44, StringComparison.OrdinalIgnoreCase))
        {
            return JwtAlgorithmNames.MLDsa44;
        }

        if (trimmed.Equals("MLDsa65", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(JwtAlgorithmNames.MLDsa65, StringComparison.OrdinalIgnoreCase))
        {
            return JwtAlgorithmNames.MLDsa65;
        }

        if (trimmed.Equals("MLDsa87", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(JwtAlgorithmNames.MLDsa87, StringComparison.OrdinalIgnoreCase))
        {
            return JwtAlgorithmNames.MLDsa87;
        }

        return trimmed.ToUpperInvariant();
    }

    private MlDsaSigningKey CreateMlDsa(MlDsaSigningAlgorithm alg) =>
        new()
        {
            Kid = Kid,
            Algorithm = alg,
            IsActiveSigningKey = IsActiveSigningKey,
            Pem = Pem,
            PrivateSeedBase64Url = PrivateSeedBase64Url,
            PublicKeyBase64Url = PublicKeyBase64Url,
            JwkJson = JwkJson,
        };

    private EcdsaSigningKey CreateEcdsa(EcdsaSigningAlgorithm alg) =>
        new()
        {
            Kid = Kid,
            Algorithm = alg,
            IsActiveSigningKey = IsActiveSigningKey,
            AllowDeprecatedAlgorithmForSigning = AllowDeprecatedAlgorithmForSigning,
            Pem = Pem,
        };

    private RsaSigningKey CreateRsa(RsaSigningAlgorithm alg) =>
        new()
        {
            Kid = Kid,
            Algorithm = alg,
            IsActiveSigningKey = IsActiveSigningKey,
            Pem = Pem,
        };

    private HmacSigningKey CreateHmac(HmacSigningAlgorithm alg) =>
        new()
        {
            Kid = Kid,
            Algorithm = alg,
            IsActiveSigningKey = IsActiveSigningKey,
            SymmetricKey = SymmetricKey,
        };
}
