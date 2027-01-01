using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AwesomeAssertions;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

public sealed class JwtConfigurationEdgeCaseTests
{
    [Fact]
    public void IssuerValidationReportsEveryInvalidLifetimeCapacityAndMfaSetting()
    {
        var options = new IdentityJwtOptions
        {
            AccessTokenLifetime = TimeSpan.Zero,
            RefreshTokenLifetime = TimeSpan.Zero,
            AbsoluteSessionLifetime = TimeSpan.FromSeconds(-1),
            InMemoryRefreshTokenCapacity = 0,
            InMemoryRevocationCapacity = -1,
        };
        options.Mfa.AuthenticatorIssuer = " ";
        options.Mfa.AuthenticatorHashAlgorithm = (TotpHashAlgorithm)999;
        options.Mfa.ChallengeLifetime = TimeSpan.FromHours(2);
        options.Mfa.MaxChallengeAttempts = 21;
        options.Mfa.ResendCooldown = TimeSpan.FromSeconds(-1);
        options.Mfa.MaxResendCount = -1;
        options.Mfa.OtpReplayWindow = TimeSpan.FromSeconds(29);
        options.Mfa.RecoveryCodeCount = 51;
        options.Mfa.PublicSetupBaseUri = new Uri("/mfa/setup", UriKind.Relative);

        var result = new IdentityJwtOptionsValidator().Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(
        [
            "AccessTokenLifetime must be positive.",
            "RefreshTokenLifetime must be positive.",
            "AbsoluteSessionLifetime must be greater than or equal to RefreshTokenLifetime.",
            "InMemoryRefreshTokenCapacity must be positive.",
            "InMemoryRevocationCapacity must be positive.",
            "Mfa.AuthenticatorIssuer must be specified.",
            "Mfa.AuthenticatorHashAlgorithm must be a supported TotpHashAlgorithm value.",
            "Mfa.ChallengeLifetime must be positive and at most 1 hour.",
            "Mfa.MaxChallengeAttempts must be between 1 and 20.",
            "Mfa.ResendCooldown cannot be negative.",
            "Mfa.MaxResendCount cannot be negative.",
            "Mfa.OtpReplayWindow must be at least 30 seconds.",
            "Mfa.RecoveryCodeCount must be between 1 and 50.",
            "Mfa.PublicSetupBaseUri must be an absolute URI when configured.",
        ]);
    }

    [Fact]
    public void ValidatorRejectsBlankValuesDuplicateKeyIdsAndOutOfRangeClockSkew()
    {
        var options = new IdentityJwtValidationOptions
        {
            AuthenticationScheme = " ",
            Issuer = " ",
            ClockSkew = TimeSpan.FromMinutes(16),
        };
        options.Audiences.Add(" ");
        options.SigningKeys.Add(new HmacSigningKey { Kid = " " });
        options.SigningKeys.Add(CreateHmacKey(HmacSigningAlgorithm.HS256));
        options.SigningKeys.Add(CreateHmacKey(HmacSigningAlgorithm.HS512));

        var result = new IdentityJwtValidationOptionsValidator().Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().BeEquivalentTo(
            "AuthenticationScheme must be specified.",
            "Issuer must be specified.",
            "Audiences cannot contain empty values.",
            "ClockSkew must be between 0 and 15 minutes.",
            "Every SigningKey must specify a non-empty Kid.",
            "Duplicate SigningKey Kid 'hmac' is not allowed.");
    }

    [Fact]
    public void IssuerRequiresAnActiveSigningKeyAndValidClaimKindFilters()
    {
        var options = new IdentityJwtOptions
        {
            Issuer = "issuer",
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        options.Audiences.Add("audience");
        var key = CreateHmacKey(HmacSigningAlgorithm.HS256);
        key.IsActiveSigningKey = false;
        options.SigningKeys.Add(key);
        var validator = new IdentityJwtOptionsValidator();

        validator.Validate(name: null, options).Failures.Should().ContainSingle()
            .Which.Should().Be("At least one SigningKey must have IsActiveSigningKey = true.");
        key.IsActiveSigningKey = true;
        options.ClaimKinds.CacheDuration = TimeSpan.FromSeconds(-1);
        options.ClaimKinds.AccessTokenClaimKinds.Add(" ");
        options.ClaimKinds.TransformationClaimKinds.Add(string.Empty);

        validator.Validate(name: null, options).Failures.Should().BeEquivalentTo(
            "ClaimKinds.CacheDuration cannot be negative.",
            "ClaimKinds.AccessTokenClaimKinds cannot contain empty values.",
            "ClaimKinds.TransformationClaimKinds cannot contain empty values.");
    }

    [Theory]
    [InlineData(HmacSigningAlgorithm.HS384, 48)]
    [InlineData(HmacSigningAlgorithm.HS512, 64)]
    public void HmacSigningKeysEnforceAlgorithmSpecificUtf8Length(HmacSigningAlgorithm algorithm, int minimum)
    {
        var options = new IdentityJwtValidationOptions { Issuer = "issuer" };
        options.Audiences.Add("audience");
        var key = CreateHmacKey(algorithm);
        key.SymmetricKey = new string('é', (minimum / 2) - 1);
        options.SigningKeys.Add(key);
        var validator = new IdentityJwtValidationOptionsValidator();

        validator.Validate(name: null, options).Failures.Should().ContainSingle().Which.Should()
            .Contain(string.Create(CultureInfo.InvariantCulture, $"{minimum} UTF-8 bytes"));
        key.SymmetricKey += 'é';
        validator.Validate(name: null, options).Succeeded.Should().BeTrue();

        key.SymmetricKey = null;
        validator.Validate(name: null, options).Failures.Should().ContainSingle().Which.Should().Contain("requires SymmetricKey");
    }

    [Fact]
    public void ValidationAcceptsPublicKeysButIssuanceRequiresPrivateKeyAndCorrectCurve()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var key = new EcdsaSigningKey
        {
            Kid = "ec",
            Algorithm = EcdsaSigningAlgorithm.ES384,
            Pem = ecdsa.ExportSubjectPublicKeyInfoPem(),
            IsActiveSigningKey = true,
        };
        var options = new IdentityJwtOptions
        {
            Issuer = "issuer",
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        options.Audiences.Add("audience");
        options.SigningKeys.Add(key);
        var issuer = new IdentityJwtOptionsValidator();
        var validator = new IdentityJwtValidationOptionsValidator();

        validator.Validate(name: null, options).Succeeded.Should().BeTrue();
        issuer.Validate(name: null, options).Failed.Should().BeTrue();
        key.Pem = ecdsa.ExportECPrivateKeyPem();
        issuer.Validate(name: null, options).Succeeded.Should().BeTrue();
        key.Algorithm = EcdsaSigningAlgorithm.ES512;
        validator.Validate(name: null, options).Failures.Should().ContainSingle().Which.Should().Contain("521-bit EC curve");
        key.Pem = null;
        validator.Validate(name: null, options).Failures.Should().ContainSingle().Which.Should().Contain("requires Pem");
    }

    [Fact]
    public void IssuerValidatorRejectsActiveEs256WithoutOptInWhileValidationAcceptsRetiringEs256()
    {
        using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
#pragma warning disable CS0618 // Intentionally validates NIST Dec 2026 ES256 deprecation policy
        var key = new EcdsaSigningKey
        {
            Kid = "ec-legacy",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            Pem = p256.ExportECPrivateKeyPem(),
            IsActiveSigningKey = true,
        };
#pragma warning restore CS0618

        var options = new IdentityJwtOptions
        {
            Issuer = "issuer",
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        options.Audiences.Add("audience");
        options.SigningKeys.Add(key);

        var issuerValidator = new IdentityJwtOptionsValidator();
        var validationValidator = new IdentityJwtValidationOptionsValidator();

        validationValidator.Validate(name: null, options).Succeeded.Should().BeTrue();
        issuerValidator.Validate(name: null, options).Failures.Should().ContainSingle()
            .Which.Should().Contain("AllowDeprecatedAlgorithmForSigning");

        key.AllowDeprecatedAlgorithmForSigning = true;
        issuerValidator.Validate(name: null, options).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void ShortAndMissingRsaKeysAreRejectedAndPs384IsAccepted()
    {
        using var rsa = RSA.Create(1024);
        var key = new RsaSigningKey
        {
            Kid = nameof(rsa),
            Algorithm = RsaSigningAlgorithm.PS384,
            Pem = rsa.ExportSubjectPublicKeyInfoPem(),
        };
        var options = new IdentityJwtValidationOptions { Issuer = "issuer" };
        options.Audiences.Add("audience");
        options.SigningKeys.Add(key);
        var validator = new IdentityJwtValidationOptionsValidator();
        validator.Validate(name: null, options).Failures.Should().ContainSingle().Which.Should().Contain("2048-bit RSA");

        key.Pem = null;
        validator.Validate(name: null, options).Failures.Should().ContainSingle().Which.Should().Contain("requires Pem");
        using var strongRsa = RSA.Create(2048);
        key.Pem = strongRsa.ExportSubjectPublicKeyInfoPem();
        validator.Validate(name: null, options).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void UnkeyedCompatibilityVerifiesOnlyOpaqueTokensAndRejectsMalformedHashes()
    {
        const string token = "opaque-test-value";
        var options = new IdentityJwtOptions { AllowUnkeyedSha256InDevelopment = true };
        var hasher = new HmacTokenSecretHasher(options);
        var digest = hasher.HashToken(token);

        digest.HashHex.Should().Be(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))));
        hasher.ComputeCandidateTokenHashes(token).Should().ContainSingle().Which.Should().Be(digest);
        hasher.ComputeCandidateTokenHashes(" ").Should().BeEmpty();
        hasher.VerifyToken(token, digest.HashHex, digest.KeyId).Should().BeTrue();
        hasher.VerifyToken(" ", digest.HashHex, digest.KeyId).Should().BeFalse();
        hasher.VerifyToken(token, "not-hex", digest.KeyId).Should().BeFalse();
        hasher.VerifyScopedCode("login", "123456", digest.HashHex, digest.KeyId).Should().BeFalse();
        hasher.VerifyScopedCode(" ", "123456", digest.HashHex, digest.KeyId).Should().BeFalse();
        FluentActions.Invoking(() => hasher.HashScopedCode("login", "123456")).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => hasher.GenerateOpaqueToken(byteCount: 15)).Should().Throw<ArgumentOutOfRangeException>();

        options.AllowUnkeyedSha256InDevelopment = false;
        var strict = new HmacTokenSecretHasher(options);
        strict.VerifyToken(token, digest.HashHex, digest.KeyId).Should().BeFalse();
        FluentActions.Invoking(() => strict.HashToken(token)).Should().Throw<InvalidOperationException>();
    }

    private static HmacSigningKey CreateHmacKey(HmacSigningAlgorithm algorithm) =>
        new()
        {
            Kid = "hmac",
            Algorithm = algorithm,
            SymmetricKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
        };
}
