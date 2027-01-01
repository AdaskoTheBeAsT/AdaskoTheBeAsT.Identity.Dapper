using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using AwesomeAssertions;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using MSOptions = Microsoft.Extensions.Options.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

public sealed class CryptographyAndOptionsTests
{
    [Fact]
    public void HmacHasherDeterministicallyHashesAndSupportsKeyRotation()
    {
        var oldKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var activeKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        var v1Options = new IdentityJwtOptions
        {
            TokenHashKeyId = "hk-v1",
            TokenHashKey = oldKey,
        };
        var v1Hasher = new HmacTokenSecretHasher(v1Options);
        var rawToken = v1Hasher.GenerateOpaqueToken();
        var v1Hashed = v1Hasher.HashToken(rawToken);
        var v1HashedAgain = v1Hasher.HashToken(rawToken);

        v1Hashed.KeyId.Should().Be("hmac-sha256:hk-v1");
        v1Hashed.HashHex.Should().Be(v1HashedAgain.HashHex);
        v1Hashed.HashHex.Should().HaveLength(64);

        var v2Options = new IdentityJwtOptions
        {
            TokenHashKeyId = "hk-v2",
            TokenHashKey = activeKey,
        };
        v2Options.PreviousTokenHashKeys.Add(new TokenHashKeyDescriptor { KeyId = "hk-v1", Key = oldKey });
        var v2Hasher = new HmacTokenSecretHasher(v2Options);

        v2Hasher.VerifyToken(rawToken, v1Hashed.HashHex, v1Hashed.KeyId).Should().BeTrue();
        v2Hasher.VerifyToken(rawToken, v1Hashed.HashHex, "hk-v1").Should().BeTrue();
        v2Hasher.VerifyToken(rawToken + "tampered", v1Hashed.HashHex, v1Hashed.KeyId).Should().BeFalse();
        v2Hasher.VerifyToken(rawToken, v1Hashed.HashHex, "unknown-kid").Should().BeFalse();
        v2Hasher.ComputeCandidateTokenHashes(rawToken).Should().HaveCount(2);
    }

    [Fact]
    public void HmacHasherScopesOtpSecretsAndGeneratesSixDigitCodes()
    {
        var options = new IdentityJwtOptions
        {
            TokenHashKeyId = "hk-otp",
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        var hasher = new HmacTokenSecretHasher(options);
        var code = hasher.GenerateSixDigitCode();

        code.Should().HaveLength(6);
        code.All(char.IsAsciiDigit).Should().BeTrue();

        var scopeA = $"mfa-otp:{Guid.NewGuid():N}";
        var scopeB = $"mfa-otp:{Guid.NewGuid():N}";
        var scopedA = hasher.HashScopedCode(scopeA, code);
        var scopedB = hasher.HashScopedCode(scopeB, code);

        scopedA.HashHex.Should().NotBe(scopedB.HashHex);
        hasher.VerifyScopedCode(scopeA, code, scopedA.HashHex, scopedA.KeyId).Should().BeTrue();
        hasher.VerifyScopedCode(scopeB, code, scopedA.HashHex, scopedA.KeyId).Should().BeFalse();
    }

    [Theory]
    [InlineData(JwtAlgorithmNames.ES256)]
    [InlineData(JwtAlgorithmNames.ES384)]
    [InlineData(JwtAlgorithmNames.ES512)]
    [InlineData(JwtAlgorithmNames.PS256)]
    [InlineData(JwtAlgorithmNames.PS384)]
    [InlineData(JwtAlgorithmNames.PS512)]
    [InlineData(JwtAlgorithmNames.RS256)]
    [InlineData(JwtAlgorithmNames.RS384)]
    [InlineData(JwtAlgorithmNames.RS512)]
    [InlineData(JwtAlgorithmNames.HS256)]
    [InlineData(JwtAlgorithmNames.HS384)]
    [InlineData(JwtAlgorithmNames.HS512)]
    public async Task SupportedAlgorithmsSignAndValidateAccessTokensAsync(string algorithm)
    {
        var descriptor = CreateKeyDescriptor("k-main", algorithm, canSign: true);
        var options = CreateValidIssuerOptions(descriptor);
        var validationOptions = CreateValidationOptionsFromIssuer(options);

        using var signingProvider = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(options));
        using var validationProvider = new DefaultJwtValidationKeysProvider(MSOptions.Create(validationOptions));
        var generator = new JwtTokenGenerator(MSOptions.Create(options), signingProvider, new AdjustableTimeProvider());

        var issued = await generator.GenerateAccessTokenAsync(
            new JwtTokenDescriptorContext(
                "user-42",
                "sess-99",
                ["pwd", "mfa"],
                [new Claim("tenant", "alpha")]),
            TestContext.Current.CancellationToken);

        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        handler.ReadJsonWebToken(issued.AccessToken).Alg.Should().Be(algorithm);
        var result = await handler.ValidateTokenAsync(
            issued.AccessToken,
            BuildValidationParameters(validationOptions, validationProvider));

        result.IsValid.Should().BeTrue();
        result.ClaimsIdentity.FindFirst("sub")!.Value.Should().Be("user-42");
        result.ClaimsIdentity.FindFirst("sid")!.Value.Should().Be("sess-99");
        result.ClaimsIdentity.FindFirst("tenant")!.Value.Should().Be("alpha");
    }

    [Fact]
    public async Task KidKeyRotationValidatesTokensSignedByRetiredAndActiveKeysAsync()
    {
        using var ecOld = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var ecNew = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var oldPublic = ecOld.ExportSubjectPublicKeyInfoPem();
        var newPublic = ecNew.ExportSubjectPublicKeyInfoPem();
        var time = new AdjustableTimeProvider();

#pragma warning disable CS0618 // Intentionally verifies rotation off retiring ES256 onto ES384
        var oldOptions = CreateValidIssuerOptions(new EcdsaSigningKey
        {
            Kid = "kid-2025",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            AllowDeprecatedAlgorithmForSigning = true,
            Pem = ecOld.ExportECPrivateKeyPem(),
            IsActiveSigningKey = true,
        });
        using var oldSigner = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(oldOptions));
        var legacyToken = await new JwtTokenGenerator(MSOptions.Create(oldOptions), oldSigner, time)
            .GenerateAccessTokenAsync(new JwtTokenDescriptorContext("u-1", "s-1", ["pwd"], []), TestContext.Current.CancellationToken);

        var rotatedOptions = CreateValidIssuerOptions(
            new EcdsaSigningKey { Kid = "kid-2025", Algorithm = EcdsaSigningAlgorithm.ES256, Pem = oldPublic, IsActiveSigningKey = false },
            new EcdsaSigningKey { Kid = "kid-2026", Algorithm = EcdsaSigningAlgorithm.ES384, Pem = ecNew.ExportECPrivateKeyPem(), IsActiveSigningKey = true });
        using var newSigner = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(rotatedOptions));
        var freshToken = await new JwtTokenGenerator(MSOptions.Create(rotatedOptions), newSigner, time)
            .GenerateAccessTokenAsync(new JwtTokenDescriptorContext("u-1", "s-2", ["pwd"], []), TestContext.Current.CancellationToken);

        var validatorOptions = CreateValidationOptionsFromIssuer(rotatedOptions);
        validatorOptions.SigningKeys.Clear();
        validatorOptions.SigningKeys.Add(new EcdsaSigningKey { Kid = "kid-2025", Algorithm = EcdsaSigningAlgorithm.ES256, Pem = oldPublic, IsActiveSigningKey = false });
        validatorOptions.SigningKeys.Add(new EcdsaSigningKey { Kid = "kid-2026", Algorithm = EcdsaSigningAlgorithm.ES384, Pem = newPublic, IsActiveSigningKey = false });
#pragma warning restore CS0618
        using var keysProvider = new DefaultJwtValidationKeysProvider(MSOptions.Create(validatorOptions));
        var parameters = BuildValidationParameters(validatorOptions, keysProvider);
        var handler = new JsonWebTokenHandler { MapInboundClaims = false };

        (await handler.ValidateTokenAsync(legacyToken.AccessToken, parameters)).IsValid.Should().BeTrue();
        (await handler.ValidateTokenAsync(freshToken.AccessToken, parameters)).IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task UnsignedAlgNoneAndAlgorithmConfusionTokensAreRejectedAsync()
    {
        using var rsa = RSA.Create(2048);
        var publicPem = rsa.ExportSubjectPublicKeyInfoPem();
        var validationOptions = new IdentityJwtValidationOptions { Issuer = "https://auth.example.test" };
        validationOptions.Audiences.Add("https://api.example.test");
        validationOptions.SigningKeys.Add(new RsaSigningKey
        {
            Kid = "rsa-pub",
            Algorithm = RsaSigningAlgorithm.RS256,
            Pem = publicPem,
            IsActiveSigningKey = false,
        });

        using var keysProvider = new DefaultJwtValidationKeysProvider(MSOptions.Create(validationOptions));
        var parameters = BuildValidationParameters(validationOptions, keysProvider);
        var handler = new JsonWebTokenHandler { MapInboundClaims = false };

        var headerNone = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}");
        var payload = Base64UrlEncoder.Encode(
            "{\"iss\":\"https://auth.example.test\",\"aud\":\"https://api.example.test\",\"sub\":\"admin\",\"exp\":4102444800}");
        (await handler.ValidateTokenAsync($"{headerNone}.{payload}.", parameters)).IsValid.Should().BeFalse();

        var confusionKeyBytes = SHA256.HashData(Encoding.UTF8.GetBytes(publicPem));
        var hsKey = new SymmetricSecurityKey(confusionKeyBytes) { KeyId = "rsa-pub" };
        var forged = handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://auth.example.test",
            Audience = "https://api.example.test",
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(hsKey, SecurityAlgorithms.HmacSha256),
        });
        (await handler.ValidateTokenAsync(forged, parameters)).IsValid.Should().BeFalse();
    }

    [Fact]
    public void OptionsValidatorRejectsWeakKeysMissingSecretsInsecureHttpAndUnkeyedHashOutsideDev()
    {
        var prodValidator = new IdentityJwtOptionsValidator(new HostingEnvironment { EnvironmentName = "Production" });
        prodValidator.Validate(name: null, new IdentityJwtOptions()).Failed.Should().BeTrue();

        var unkeyedInProd = CreateValidIssuerOptions(CreateKeyDescriptor("k1", JwtAlgorithmNames.ES384, canSign: true));
        unkeyedInProd.TokenHashKey = null;
        unkeyedInProd.AllowUnkeyedSha256InDevelopment = true;
        prodValidator.Validate(name: null, unkeyedInProd).Failed.Should().BeTrue();

        var weakHs = CreateValidIssuerOptions(new HmacSigningKey
        {
            Kid = "weak",
            Algorithm = HmacSigningAlgorithm.HS256,
            SymmetricKey = "too-short",
            IsActiveSigningKey = true,
        });
        prodValidator.Validate(name: null, weakHs).Failed.Should().BeTrue();

        var insecureSetupUri = CreateValidIssuerOptions(CreateKeyDescriptor("k2", JwtAlgorithmNames.ES384, canSign: true));
        insecureSetupUri.Mfa.PublicSetupBaseUri = new Uri("http://portal.example.test/setup");
        prodValidator.Validate(name: null, insecureSetupUri).Failed.Should().BeTrue();

        var devValidator = new IdentityJwtOptionsValidator(new HostingEnvironment { EnvironmentName = "Development" });
        var devUnkeyedWithOtp = CreateValidIssuerOptions(CreateKeyDescriptor("k-dev-otp", JwtAlgorithmNames.ES384, canSign: true));
        devUnkeyedWithOtp.TokenHashKey = null;
        devUnkeyedWithOtp.AllowUnkeyedSha256InDevelopment = true;
        devValidator.Validate(name: null, devUnkeyedWithOtp).Failed.Should().BeTrue();

        var devValid = CreateValidIssuerOptions(CreateKeyDescriptor("k-dev", JwtAlgorithmNames.ES384, canSign: true));
        devValid.TokenHashKey = null;
        devValid.AllowUnkeyedSha256InDevelopment = true;
        devValid.Mfa.AllowEmailMfa = false;
        devValid.Mfa.AllowSmsMfa = false;
        devValidator.Validate(name: null, devValid).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Rfc6238ReferenceHelperMatchesStandardTestVector()
    {
        const string rfcSecretBase32 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var vectorTime = DateTimeOffset.FromUnixTimeSeconds(59);
        Rfc6238TestHelper.ComputeTotp(rfcSecretBase32, vectorTime).Should().Be("287082");

        var sha256Seed = Encoding.ASCII.GetBytes("12345678901234567890123456789012");
        Rfc6238TestHelper.ComputeTotpFromRawKey(sha256Seed, vectorTime, TotpHashAlgorithm.Sha256).Should().Be("119246");

        var sha512Seed = Encoding.ASCII.GetBytes("1234567890123456789012345678901234567890123456789012345678901234");
        Rfc6238TestHelper.ComputeTotpFromRawKey(sha512Seed, vectorTime, TotpHashAlgorithm.Sha512).Should().Be("693936");
    }

    [Fact]
    public void Es512JwksExportsNistP521PublicKeyWithoutPrivateParameters()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP521);
        var options = new IdentityJwtValidationOptions { Issuer = "https://auth.example.test" };
        options.Audiences.Add("https://api.example.test");
        options.SigningKeys.Add(new EcdsaSigningKey
        {
            Kid = "ec-p521",
            Algorithm = EcdsaSigningAlgorithm.ES512,
            Pem = ecdsa.ExportECPrivateKeyPem(),
            IsActiveSigningKey = true,
        });

        using var validationProvider = new DefaultJwtValidationKeysProvider(MSOptions.Create(options));
        var jwksProvider = new DefaultJwtJwksProvider(validationProvider);
        var jwks = jwksProvider.GetJwks(JwksKeyFilter.ClassicalOnly);

        var key = jwks.Keys.Should().ContainSingle().Subject;
        key.Kid.Should().Be("ec-p521");
        key.Kty.Should().Be(JsonWebAlgorithmsKeyTypes.EllipticCurve);
        key.Crv.Should().Be("P-521");
        key.Alg.Should().Be(JwtAlgorithmNames.ES512);
        key.D.Should().BeNull();
    }

    private static JwtSigningKey CreateKeyDescriptor(
        string keyId,
        string algorithm,
        bool canSign) =>
        algorithm switch
        {
            JwtAlgorithmNames.ES256 or JwtAlgorithmNames.ES384 or JwtAlgorithmNames.ES512 =>
                CreateEcdsaKeyDescriptor(keyId, algorithm, canSign),
            JwtAlgorithmNames.PS256 or JwtAlgorithmNames.PS384 or JwtAlgorithmNames.PS512 or
            JwtAlgorithmNames.RS256 or JwtAlgorithmNames.RS384 or JwtAlgorithmNames.RS512 =>
                CreateRsaKeyDescriptor(keyId, algorithm, canSign),
            JwtAlgorithmNames.HS256 or JwtAlgorithmNames.HS384 or JwtAlgorithmNames.HS512 =>
                CreateHmacKeyDescriptor(keyId, algorithm, canSign),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
        };

    private static EcdsaSigningKey CreateEcdsaKeyDescriptor(string keyId, string algorithm, bool canSign)
    {
#pragma warning disable CS0618 // Intentionally tests explicit opt-in ES256 transition signing
        var (curve, alg, allowDeprecated) = algorithm switch
        {
            JwtAlgorithmNames.ES256 => (ECCurve.NamedCurves.nistP256, EcdsaSigningAlgorithm.ES256, canSign),
            JwtAlgorithmNames.ES384 => (ECCurve.NamedCurves.nistP384, EcdsaSigningAlgorithm.ES384, false),
            JwtAlgorithmNames.ES512 => (ECCurve.NamedCurves.nistP521, EcdsaSigningAlgorithm.ES512, false),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
        };
#pragma warning restore CS0618

        using var ecdsa = ECDsa.Create(curve);
        return new EcdsaSigningKey
        {
            Kid = keyId,
            Algorithm = alg,
            AllowDeprecatedAlgorithmForSigning = allowDeprecated,
            Pem = ecdsa.ExportECPrivateKeyPem(),
            IsActiveSigningKey = canSign,
        };
    }

    private static RsaSigningKey CreateRsaKeyDescriptor(string keyId, string algorithm, bool canSign)
    {
        using var rsa = RSA.Create(2048);
        var rsaAlg = algorithm switch
        {
            JwtAlgorithmNames.PS256 => RsaSigningAlgorithm.PS256,
            JwtAlgorithmNames.PS384 => RsaSigningAlgorithm.PS384,
            JwtAlgorithmNames.PS512 => RsaSigningAlgorithm.PS512,
            JwtAlgorithmNames.RS384 => RsaSigningAlgorithm.RS384,
            JwtAlgorithmNames.RS512 => RsaSigningAlgorithm.RS512,
            _ => RsaSigningAlgorithm.RS256,
        };
        return new RsaSigningKey { Kid = keyId, Algorithm = rsaAlg, Pem = rsa.ExportRSAPrivateKeyPem(), IsActiveSigningKey = canSign };
    }

    private static HmacSigningKey CreateHmacKeyDescriptor(string keyId, string algorithm, bool canSign)
    {
        var hmacAlg = algorithm switch
        {
            JwtAlgorithmNames.HS384 => HmacSigningAlgorithm.HS384,
            JwtAlgorithmNames.HS512 => HmacSigningAlgorithm.HS512,
            _ => HmacSigningAlgorithm.HS256,
        };
        return new HmacSigningKey
        {
            Kid = keyId,
            Algorithm = hmacAlg,
            SymmetricKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)),
            IsActiveSigningKey = canSign,
        };
    }

    private static IdentityJwtOptions CreateValidIssuerOptions(params JwtSigningKey[] keys)
    {
        var options = new IdentityJwtOptions
        {
            Issuer = "https://auth.example.test",
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        options.Audiences.Add("https://api.example.test");
        foreach (var k in keys)
        {
            options.SigningKeys.Add(k);
        }

        return options;
    }

    private static IdentityJwtValidationOptions CreateValidationOptionsFromIssuer(IdentityJwtOptions issuerOptions)
    {
        var validation = new IdentityJwtValidationOptions { Issuer = issuerOptions.Issuer };
        foreach (var aud in issuerOptions.Audiences)
        {
            validation.Audiences.Add(aud);
        }

        foreach (var key in issuerOptions.SigningKeys)
        {
            validation.SigningKeys.Add(key);
        }

        return validation;
    }

    private static TokenValidationParameters BuildValidationParameters(
        IdentityJwtValidationOptions cfg,
        DefaultJwtValidationKeysProvider keysProvider) =>
        new()
        {
            ValidateIssuer = true,
            ValidIssuer = cfg.Issuer,
            ValidateAudience = true,
            ValidAudiences = cfg.Audiences.ToArray(),
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = keysProvider.GetValidationKeys(),
            ValidAlgorithms = keysProvider.GetValidAlgorithms(),
            ClockSkew = cfg.ClockSkew,
        };
}
