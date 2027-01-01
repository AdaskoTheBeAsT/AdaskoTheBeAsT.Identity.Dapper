using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Models;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using MSOptions = Microsoft.Extensions.Options.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

#pragma warning disable SYSLIB5006 // MLDsa / CertificateRequest(MLDsa) experimental diagnostic

public sealed class PostQuantumMlDsaTests
{
    [Theory]
    [InlineData(MlDsaSigningAlgorithm.MLDsa44, JwtAlgorithmNames.MLDsa44)]
    [InlineData(MlDsaSigningAlgorithm.MLDsa65, JwtAlgorithmNames.MLDsa65)]
    [InlineData(MlDsaSigningAlgorithm.MLDsa87, JwtAlgorithmNames.MLDsa87)]
    public async Task MlDsaAlgorithmsSignAndValidateAcrossPemSeedJwkAndX509FormatsAsync(
        MlDsaSigningAlgorithm algorithm,
        string expectedJoseAlg)
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        var ct = TestContext.Current.CancellationToken;
        using var mldsa = MLDsa.GenerateKey(ResolveNativeAlgorithm(algorithm));
        var seed = mldsa.ExportMLDsaPrivateSeed();
        var pub = mldsa.ExportMLDsaPublicKey();
        var pubBase64Url = Base64UrlEncoder.Encode(pub);
        var privateJwk = JsonSerializer.Serialize(new
        {
            kty = "AKP",
            alg = expectedJoseAlg,
            kid = "pqc-jwk",
            pub = pubBase64Url,
            priv = Base64UrlEncoder.Encode(seed),
        });
        var publicJwk = JsonSerializer.Serialize(new
        {
            kty = "AKP",
            alg = expectedJoseAlg,
            kid = "pqc-jwk",
            pub = pubBase64Url,
        });

        var certRequest = new CertificateRequest("CN=identity-dapper-mldsa-test", mldsa);
        using var fullCert = certRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        using var publicOnlyCert = X509CertificateLoader.LoadCertificate(fullCert.RawData);

        var pairs = new (MlDsaSigningKey Signer, MlDsaSigningKey Verifier)[]
        {
            (
                new MlDsaSigningKey { Kid = "pqc-pem", Algorithm = algorithm, Pem = mldsa.ExportPkcs8PrivateKeyPem(), IsActiveSigningKey = true },
                new MlDsaSigningKey { Kid = "pqc-pem", Algorithm = algorithm, Pem = mldsa.ExportSubjectPublicKeyInfoPem(), IsActiveSigningKey = false }),
            (
                new MlDsaSigningKey { Kid = "pqc-seed-bytes", Algorithm = algorithm, PrivateSeed = seed, IsActiveSigningKey = true },
                new MlDsaSigningKey { Kid = "pqc-seed-bytes", Algorithm = algorithm, PublicKey = pub, IsActiveSigningKey = false }),
            (
                new MlDsaSigningKey { Kid = "pqc-seed-b64u", Algorithm = algorithm, PrivateSeedBase64Url = Base64UrlEncoder.Encode(seed), IsActiveSigningKey = true },
                new MlDsaSigningKey { Kid = "pqc-seed-b64u", Algorithm = algorithm, PublicKeyBase64Url = pubBase64Url, IsActiveSigningKey = false }),
            (
                new MlDsaSigningKey { Kid = "pqc-jwk", Algorithm = algorithm, JwkJson = privateJwk, IsActiveSigningKey = true },
                new MlDsaSigningKey { Kid = "pqc-jwk", Algorithm = algorithm, JwkJson = publicJwk, IsActiveSigningKey = false }),
            (
                new MlDsaSigningKey { Kid = "pqc-x509", Algorithm = algorithm, Certificate = fullCert, IsActiveSigningKey = true },
                new MlDsaSigningKey { Kid = "pqc-x509", Algorithm = algorithm, Certificate = publicOnlyCert, IsActiveSigningKey = false }),
        };

        foreach (var (signerKey, verifierKey) in pairs)
        {
            await AssertMlDsaRoundTripAsync(signerKey, verifierKey, expectedJoseAlg, ct);
        }
    }

    [Fact]
    public async Task RollingMigrationFromEs256ToMlDsa65ValidatesBothAndEnforcesPerKidAlgorithmBindingAsync()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        var ct = TestContext.Current.CancellationToken;
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var mldsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var time = new AdjustableTimeProvider();

        var esPrivate = ecdsa.ExportECPrivateKeyPem();
        var esPublic = ecdsa.ExportSubjectPublicKeyInfoPem();
        var pqSeed = mldsa.ExportMLDsaPrivateSeed();
        var pqPublic = mldsa.ExportMLDsaPublicKey();

#pragma warning disable CS0618 // Intentionally verifies rolling migration off retiring ES256 onto ML-DSA-65
        var legacyToken = await MintTokenAsync(
            new EcdsaSigningKey
            {
                Kid = "es256-2025",
                Algorithm = EcdsaSigningAlgorithm.ES256,
                AllowDeprecatedAlgorithmForSigning = true,
                Pem = esPrivate,
                IsActiveSigningKey = true,
            },
            time,
            ct);
        var pqcToken = await MintTokenAsync(
            new MlDsaSigningKey { Kid = "mldsa-2026", Algorithm = MlDsaSigningAlgorithm.MLDsa65, PrivateSeed = pqSeed, IsActiveSigningKey = true },
            time,
            ct);
        var spoofedKidToken = await MintTokenAsync(
            new EcdsaSigningKey
            {
                Kid = "mldsa-2026",
                Algorithm = EcdsaSigningAlgorithm.ES256,
                AllowDeprecatedAlgorithmForSigning = true,
                Pem = esPrivate,
                IsActiveSigningKey = true,
            },
            time,
            ct);

        await using var resourceApi = await StartResourceApiAsync(
            time,
            [
                new EcdsaSigningKey { Kid = "es256-2025", Algorithm = EcdsaSigningAlgorithm.ES256, Pem = esPublic, IsActiveSigningKey = false },
                new MlDsaSigningKey { Kid = "mldsa-2026", Algorithm = MlDsaSigningAlgorithm.MLDsa65, PublicKey = pqPublic, IsActiveSigningKey = false },
            ],
            ct);
#pragma warning restore CS0618

        var keysProvider = resourceApi.Services.GetRequiredService<IJwtValidationKeysProvider>();
        keysProvider.ResolveValidationKeys("es256-2025", JwtAlgorithmNames.ES256).Should().ContainSingle();
        keysProvider.ResolveValidationKeys("es256-2025", JwtAlgorithmNames.MLDsa65).Should().BeEmpty();
        keysProvider.ResolveValidationKeys("mldsa-2026", JwtAlgorithmNames.MLDsa65).Should().ContainSingle();
        keysProvider.ResolveValidationKeys("mldsa-2026", JwtAlgorithmNames.ES256).Should().BeEmpty();

        using var client = resourceApi.GetTestClient();
        (await SendBearerStatusAsync(client, legacyToken.AccessToken, ct)).Should().Be(HttpStatusCode.OK);
        (await SendBearerStatusAsync(client, pqcToken.AccessToken, ct)).Should().Be(HttpStatusCode.OK);
        (await SendBearerStatusAsync(client, spoofedKidToken.AccessToken, ct)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void MlDsaSigningKeyValidationRejectsMismatchedParameterSetAndInvalidMaterial()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        using var mldsa44 = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa44);
        var validator = new IdentityJwtValidationOptionsValidator();
        var issuerValidator = new IdentityJwtOptionsValidator();

        var wrongParamSet = new IdentityJwtValidationOptions { Issuer = "issuer" };
        wrongParamSet.Audiences.Add("api");
        wrongParamSet.SigningKeys.Add(new MlDsaSigningKey
        {
            Kid = "wrong-alg",
            Algorithm = MlDsaSigningAlgorithm.MLDsa65,
            Pem = mldsa44.ExportSubjectPublicKeyInfoPem(),
        });
        validator.Validate(name: null, wrongParamSet).Failed.Should().BeTrue();

        var badSeed = new IdentityJwtValidationOptions { Issuer = "issuer" };
        badSeed.Audiences.Add("api");
        badSeed.SigningKeys.Add(new MlDsaSigningKey
        {
            Kid = "bad-seed",
            Algorithm = MlDsaSigningAlgorithm.MLDsa65,
            PrivateSeed = new byte[16],
        });
        validator.Validate(name: null, badSeed).Failures.Should().ContainSingle().Which.Should().Contain("32-byte");

        var publicOnlyForSigning = new IdentityJwtOptions
        {
            Issuer = "issuer",
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        publicOnlyForSigning.Audiences.Add("api");
        publicOnlyForSigning.SigningKeys.Add(new MlDsaSigningKey
        {
            Kid = "pub-only",
            Algorithm = MlDsaSigningAlgorithm.MLDsa44,
            PublicKey = mldsa44.ExportMLDsaPublicKey(),
            IsActiveSigningKey = true,
        });
        validator.Validate(name: null, publicOnlyForSigning).Succeeded.Should().BeTrue();
        issuerValidator.Validate(name: null, publicOnlyForSigning).Failed.Should().BeTrue();
    }

    [Fact]
    public async Task CustomSigningKeyAndCustomProvidersWorkWhenUseCustomKeyProvidersIsEnabledAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var rawSecret = RandomNumberGenerator.GetBytes(32);

        var customKeyOptions = new IdentityJwtOptions
        {
            Issuer = "https://custom.example.test",
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        customKeyOptions.Audiences.Add("https://api.example.test");
        customKeyOptions.SigningKeys.Add(new CustomSigningKey
        {
            Kid = "kms-1",
            Algorithm = JwtAlgorithmNames.HS256,
            KeyFactory = _ => new JwtMaterializedKey(new SymmetricSecurityKey(rawSecret), JwtAlgorithmNames.HS256),
            IsActiveSigningKey = true,
        });
        new IdentityJwtOptionsValidator().Validate(name: null, customKeyOptions).Succeeded.Should().BeTrue();

        var customProvider = new StaticTestKeyProvider(rawSecret, "kms-ext", JwtAlgorithmNames.HS256);
        await using var harness = await JwtTestHostHarness.CreateAsync(
            configureOptions: options =>
            {
                options.SigningKeys.Clear();
                options.UseCustomKeyProviders = true;
            },
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IJwtSigningCredentialsProvider>(customProvider));
                services.Replace(ServiceDescriptor.Singleton<IJwtValidationKeysProvider>(customProvider));
            });

        await harness.SeedUserAsync("kms-user", "Strong!Pass123");
        using var loginResp = await harness.Client.PostAsJsonAsync(
            "/auth/login",
            new JwtLoginRequest { UserName = "kms-user", Password = "Strong!Pass123" },
            ct);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var login = await loginResp.Content.ReadFromJsonAsync<JwtLoginResponse>(ct);
        login.Should().NotBeNull();
        login.AccessToken.Should().NotBeNullOrWhiteSpace();
        new JsonWebTokenHandler().ReadJsonWebToken(login.AccessToken).Kid.Should().Be("kms-ext");

        (await SendBearerStatusAsync(harness.Client, login.AccessToken, ct)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CustomSigningKeyPreservesCustomCryptoProviderForSigningAndValidationAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var secret = RandomNumberGenerator.GetBytes(32);
        var trackingProvider = new TrackingHmacCryptoProvider();
        var customKey = new SymmetricSecurityKey(secret)
        {
            KeyId = "custom-hsm-1",
            CryptoProviderFactory = new CryptoProviderFactory { CustomCryptoProvider = trackingProvider },
        };

        var issuerOptions = new IdentityJwtOptions
        {
            Issuer = JwtTestHostHarness.DefaultIssuer,
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        issuerOptions.Audiences.Add(JwtTestHostHarness.DefaultAudience);
        issuerOptions.SigningKeys.Add(new CustomSigningKey
        {
            Kid = "custom-hsm-1",
            Algorithm = JwtAlgorithmNames.HS256,
            SecurityKey = customKey,
            IsActiveSigningKey = true,
        });

        using var signer = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(issuerOptions));
        using var validator = new DefaultJwtValidationKeysProvider(MSOptions.Create<IdentityJwtValidationOptions>(issuerOptions));
        var generator = new JwtTokenGenerator(MSOptions.Create(issuerOptions), signer, new AdjustableTimeProvider());

        var issued = await generator.GenerateAccessTokenAsync(
            new JwtTokenDescriptorContext("u-hsm", "s-hsm", ["pwd"], []),
            ct);
        trackingProvider.SignCount.Should().BePositive();

        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var result = await handler.ValidateTokenAsync(
            issued.AccessToken,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = issuerOptions.Issuer,
                ValidateAudience = true,
                ValidAudiences = issuerOptions.Audiences.ToArray(),
                ValidateLifetime = false,
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                ValidAlgorithms = validator.GetValidAlgorithms(),
                IssuerSigningKeyResolver = (_, _, kid, _) => validator.ResolveValidationKeys(kid, JwtAlgorithmNames.HS256),
            });
        result.IsValid.Should().BeTrue();
        trackingProvider.VerifyCount.Should().BePositive();
    }

    [Fact]
    public void CustomSigningKeyRejectsMismatchedKeyIdForDirectKeyAndKeyFactory()
    {
        var secret = RandomNumberGenerator.GetBytes(32);

        var mismatchedDirect = new CustomSigningKey
        {
            Kid = "expected-kid",
            Algorithm = JwtAlgorithmNames.HS256,
            SecurityKey = new SymmetricSecurityKey(secret) { KeyId = "wrong-kid" },
        };
        Action directAct = () =>
        {
            using var materialized = mismatchedDirect.CreateSecurityKey(requirePrivateKey: false);
        };
        directAct.Should().ThrowExactly<InvalidOperationException>().WithMessage("*mismatched KeyId*");

        using var trackedDisposable = new TrackingDisposable();
        var mismatchedFactory = new CustomSigningKey
        {
            Kid = "expected-kid",
            Algorithm = JwtAlgorithmNames.HS256,
            KeyFactory = _ => new JwtMaterializedKey(
                new SymmetricSecurityKey(secret) { KeyId = "wrong-kid" },
                JwtAlgorithmNames.HS256,
                trackedDisposable),
        };
        Action factoryAct = () =>
        {
            using var materialized = mismatchedFactory.CreateSecurityKey(requirePrivateKey: false);
        };
        factoryAct.Should().ThrowExactly<InvalidOperationException>().WithMessage("*mismatched KeyId*");
        trackedDisposable.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public void BindFromConfigurationMaterializesPolymorphicSigningKeysAndHashSettings()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        using var mldsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var rsa = RSA.Create(2048);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["IdentityJwt:Issuer"] = "https://cfg.example.test",
                ["IdentityJwt:Audiences:0"] = "https://cfg-api.example.test",
                ["IdentityJwt:AccessTokenFormat"] = "Jwt",
                ["IdentityJwt:TokenHashAlgorithm"] = "HmacSha3_256",
                ["IdentityJwt:TokenHashKeyId"] = "k2",
                ["IdentityJwt:TokenHashKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                ["IdentityJwt:OpaqueTokenByteCount"] = "48",
                ["IdentityJwt:PreviousTokenHashKeys:0:KeyId"] = "k1",
                ["IdentityJwt:PreviousTokenHashKeys:0:Algorithm"] = "HmacSha256",
                ["IdentityJwt:PreviousTokenHashKeys:0:Key"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                ["IdentityJwt:SigningKeys:0:Kid"] = "pq-1",
                ["IdentityJwt:SigningKeys:0:Algorithm"] = "ML-DSA-65",
                ["IdentityJwt:SigningKeys:0:PrivateSeedBase64Url"] = Base64UrlEncoder.Encode(mldsa.ExportMLDsaPrivateSeed()),
                ["IdentityJwt:SigningKeys:0:IsActiveSigningKey"] = "true",
                ["IdentityJwt:SigningKeys:1:Kid"] = "ec-1",
                ["IdentityJwt:SigningKeys:1:Algorithm"] = "ES256",
                ["IdentityJwt:SigningKeys:1:Pem"] = ecdsa.ExportSubjectPublicKeyInfoPem(),
                ["IdentityJwt:SigningKeys:1:IsActiveSigningKey"] = "false",
                ["IdentityJwt:SigningKeys:2:Kid"] = "rsa-1",
                ["IdentityJwt:SigningKeys:2:Algorithm"] = "RS256",
                ["IdentityJwt:SigningKeys:2:Pem"] = rsa.ExportSubjectPublicKeyInfoPem(),
                ["IdentityJwt:SigningKeys:2:IsActiveSigningKey"] = "false",
                ["IdentityJwt:SigningKeys:3:Kid"] = "hs-1",
                ["IdentityJwt:SigningKeys:3:Algorithm"] = "HS256",
                ["IdentityJwt:SigningKeys:3:SymmetricKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                ["IdentityJwt:SigningKeys:3:IsActiveSigningKey"] = "false",
            })
            .Build();

        var options = new IdentityJwtOptions();
        options.BindFromConfiguration(config.GetSection("IdentityJwt"));

        options.Issuer.Should().Be("https://cfg.example.test");
        options.TokenHashAlgorithm.Should().Be(TokenSecretHashAlgorithm.HmacSha3_256);
        options.OpaqueTokenByteCount.Should().Be(48);
        options.PreviousTokenHashKeys.Should().ContainSingle();
        options.SigningKeys.Should().HaveCount(4);
        options.SigningKeys[0].Should().BeOfType<MlDsaSigningKey>();
        options.SigningKeys[1].Should().BeOfType<EcdsaSigningKey>();
        options.SigningKeys[2].Should().BeOfType<RsaSigningKey>();
        options.SigningKeys[3].Should().BeOfType<HmacSigningKey>();

        new IdentityJwtOptionsValidator().Validate(name: null, options).Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task JwksEndpointIsDisabledByDefaultAndExportsPublicRfc9964AndClassicalKeysOnlyWhenEnabledAsync()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        var ct = TestContext.Current.CancellationToken;
        await using (var defaultHarness = await JwtTestHostHarness.CreateAsync())
        {
            using var notFound = await defaultHarness.Client.GetAsync("/auth/.well-known/jwks.json", ct);
            notFound.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        await using var harness = await CreateMixedJwksHarnessAsync();
        var jwksProvider = harness.Services.GetRequiredService<IJwtJwksProvider>();
        jwksProvider.GetJwks(JwksKeyFilter.ClassicalOnly).Keys.Select(k => k.Kid)
            .Should().BeEquivalentTo("ec-primary", "rsa-jwks-1");
        jwksProvider.GetJwks(JwksKeyFilter.PostQuantumOnly).Keys.Select(k => k.Kid)
            .Should().BeEquivalentTo("pqc-jwks-1");

        using var response = await harness.Client.GetAsync("/auth/.well-known/jwks.json", ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var akpJwkJson = AssertExportedJwksPayload(await response.Content.ReadAsStringAsync(ct));

        await harness.SeedUserAsync("jwks-user", "Strong!Pass123");
        using var loginResp = await harness.Client.PostAsJsonAsync(
            "/auth/login",
            new JwtLoginRequest { UserName = "jwks-user", Password = "Strong!Pass123" },
            ct);
        var login = await loginResp.Content.ReadFromJsonAsync<JwtLoginResponse>(ct);
        login.Should().NotBeNull();
        login.AccessToken.Should().NotBeNullOrWhiteSpace();

        await using var verifierApp = await StartResourceApiAsync(
            harness.TimeProvider,
            [
                new MlDsaSigningKey
                {
                    Kid = "pqc-jwks-1",
                    Algorithm = MlDsaSigningAlgorithm.MLDsa65,
                    JwkJson = akpJwkJson,
                    IsActiveSigningKey = false,
                },
            ],
            ct);

        using var verifierClient = verifierApp.GetTestClient();
        (await SendBearerStatusAsync(verifierClient, login.AccessToken, ct)).Should().Be(HttpStatusCode.OK);
    }

    private static MLDsaAlgorithm ResolveNativeAlgorithm(MlDsaSigningAlgorithm algorithm) =>
        algorithm switch
        {
            MlDsaSigningAlgorithm.MLDsa44 => MLDsaAlgorithm.MLDsa44,
            MlDsaSigningAlgorithm.MLDsa65 => MLDsaAlgorithm.MLDsa65,
            MlDsaSigningAlgorithm.MLDsa87 => MLDsaAlgorithm.MLDsa87,
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
        };

    private static async Task<JwtTestHostHarness> CreateMixedJwksHarnessAsync()
    {
        using var mldsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        using var rsa = RSA.Create(2048);
        var pqSeed = mldsa.ExportMLDsaPrivateSeed();
        var rsaPem = rsa.ExportRSAPrivateKeyPem();

        return await JwtTestHostHarness.CreateAsync(
            configureOptions: options =>
            {
                options.SigningKeys[0].IsActiveSigningKey = false;
                options.SigningKeys.Add(new MlDsaSigningKey
                {
                    Kid = "pqc-jwks-1",
                    Algorithm = MlDsaSigningAlgorithm.MLDsa65,
                    PrivateSeed = pqSeed,
                    IsActiveSigningKey = true,
                });
                options.SigningKeys.Add(new RsaSigningKey
                {
                    Kid = "rsa-jwks-1",
                    Algorithm = RsaSigningAlgorithm.RS256,
                    Pem = rsaPem,
                    IsActiveSigningKey = false,
                });
                options.SigningKeys.Add(new HmacSigningKey
                {
                    Kid = "hs-never-exported",
                    Algorithm = HmacSigningAlgorithm.HS256,
                    SymmetricKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                    IsActiveSigningKey = false,
                });
            },
            configureEndpoints: endpoints =>
            {
                endpoints.EnableJwksEndpoint = true;
                endpoints.JwksKeyFilter = JwksKeyFilter.All;
            });
    }

    private static string AssertExportedJwksPayload(string jwksJson)
    {
        using var doc = JsonDocument.Parse(jwksJson);
        var keysArray = doc.RootElement.GetProperty("keys");
        var jwkElements = new List<JsonElement>(keysArray.GetArrayLength());
        for (var i = 0; i < keysArray.GetArrayLength(); i++)
        {
            jwkElements.Add(keysArray[i]);
        }

        jwkElements.Should().HaveCount(3);
        jwkElements.Should().NotContain(k => string.Equals(k.GetProperty("kid").GetString(), "hs-never-exported", StringComparison.Ordinal));

        var akpKey = jwkElements.Single(k => string.Equals(k.GetProperty("kid").GetString(), "pqc-jwks-1", StringComparison.Ordinal));
        akpKey.GetProperty("kty").GetString().Should().Be("AKP");
        akpKey.GetProperty("alg").GetString().Should().Be("ML-DSA-65");
        akpKey.GetProperty("use").GetString().Should().Be("sig");
        akpKey.GetProperty("pub").GetString().Should().NotBeNullOrWhiteSpace();
        akpKey.TryGetProperty("priv", out _).Should().BeFalse();

        var ecKey = jwkElements.Single(k => string.Equals(k.GetProperty("kid").GetString(), "ec-primary", StringComparison.Ordinal));
        ecKey.GetProperty("kty").GetString().Should().Be("EC");
        ecKey.TryGetProperty("d", out _).Should().BeFalse();

        var rsaKey = jwkElements.Single(k => string.Equals(k.GetProperty("kid").GetString(), "rsa-jwks-1", StringComparison.Ordinal));
        rsaKey.GetProperty("kty").GetString().Should().Be("RSA");
        rsaKey.TryGetProperty("d", out _).Should().BeFalse();
        rsaKey.TryGetProperty("p", out _).Should().BeFalse();

        return akpKey.GetRawText();
    }

    private static async Task AssertMlDsaRoundTripAsync(
        MlDsaSigningKey signerKey,
        MlDsaSigningKey verifierKey,
        string expectedJoseAlg,
        CancellationToken ct)
    {
        var issuerOptions = new IdentityJwtOptions
        {
            Issuer = JwtTestHostHarness.DefaultIssuer,
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        issuerOptions.Audiences.Add(JwtTestHostHarness.DefaultAudience);
        issuerOptions.SigningKeys.Add(signerKey);

        var validationOptions = new IdentityJwtValidationOptions
        {
            Issuer = JwtTestHostHarness.DefaultIssuer,
        };
        validationOptions.Audiences.Add(JwtTestHostHarness.DefaultAudience);
        validationOptions.SigningKeys.Add(verifierKey);

        new IdentityJwtOptionsValidator().Validate(name: null, issuerOptions).Succeeded.Should().BeTrue();
        new IdentityJwtValidationOptionsValidator().Validate(name: null, validationOptions).Succeeded.Should().BeTrue();

        var time = new AdjustableTimeProvider();
        using var signingProvider = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(issuerOptions));
        using var validationProvider = new DefaultJwtValidationKeysProvider(MSOptions.Create(validationOptions));
        var generator = new JwtTokenGenerator(MSOptions.Create(issuerOptions), signingProvider, time);

        var issued = await generator.GenerateAccessTokenAsync(
            new JwtTokenDescriptorContext("pqc-user", "pqc-session", ["pwd", "mfa"], [new Claim("tier", "quantum")]),
            ct);

        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var parsed = handler.ReadJsonWebToken(issued.AccessToken);
        parsed.Alg.Should().Be(expectedJoseAlg);
        parsed.Kid.Should().Be(signerKey.Kid);

        var validationResult = await handler.ValidateTokenAsync(
            issued.AccessToken,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = validationOptions.Issuer,
                ValidateAudience = true,
                ValidAudiences = validationOptions.Audiences.ToArray(),
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                IssuerSigningKeys = validationProvider.GetValidationKeys(),
                ValidAlgorithms = validationProvider.GetValidAlgorithms(),
                ClockSkew = validationOptions.ClockSkew,
            });

        validationResult.IsValid.Should().BeTrue();
        validationResult.ClaimsIdentity.FindFirst("sub")!.Value.Should().Be("pqc-user");
        validationResult.ClaimsIdentity.FindFirst("tier")!.Value.Should().Be("quantum");
    }

    private static async Task<IssuedAccessToken> MintTokenAsync(
        JwtSigningKey key,
        TimeProvider time,
        CancellationToken ct)
    {
        var options = new IdentityJwtOptions
        {
            Issuer = JwtTestHostHarness.DefaultIssuer,
            TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        };
        options.Audiences.Add(JwtTestHostHarness.DefaultAudience);
        options.SigningKeys.Add(key);

        using var signer = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(options));
        var generator = new JwtTokenGenerator(MSOptions.Create(options), signer, time);
        return await generator.GenerateAccessTokenAsync(
            new JwtTokenDescriptorContext("user-rot", "sess-rot", ["pwd"], []),
            ct);
    }

    private static async Task<WebApplication> StartResourceApiAsync(
        TimeProvider time,
        IReadOnlyList<JwtSigningKey> keys,
        CancellationToken ct)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(time);
        builder.Services.AddIdentityJwtValidation(v =>
        {
            v.Issuer = JwtTestHostHarness.DefaultIssuer;
            v.Audiences.Add(JwtTestHostHarness.DefaultAudience);
            foreach (var key in keys)
            {
                v.SigningKeys.Add(key);
            }
        });
        builder.Services.AddAuthorization();

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/resource/protected", () => Results.Ok(new { Ok = true })).RequireAuthorization();
        await app.StartAsync(ct);
        return app;
    }

    private static async Task<HttpStatusCode> SendBearerStatusAsync(
        HttpClient client,
        string bearerToken,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/resource/protected");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using var resp = await client.SendAsync(req, ct);
        return resp.StatusCode;
    }

    private sealed class StaticTestKeyProvider : IJwtSigningCredentialsProvider, IJwtValidationKeysProvider
    {
        private readonly SymmetricSecurityKey _key;
        private readonly string _algorithm;

        public StaticTestKeyProvider(byte[] secret, string kid, string algorithm)
        {
            _key = new SymmetricSecurityKey(secret) { KeyId = kid };
            _algorithm = algorithm;
        }

        public SigningCredentials GetSigningCredentials() => new(_key, _algorithm);

        public IReadOnlyList<SecurityKey> GetValidationKeys() => [_key];

        public IReadOnlyList<string> GetValidAlgorithms() => [_algorithm];

        public IReadOnlyList<JwtValidationKeyEntry> GetValidationKeyEntries() =>
            [new JwtValidationKeyEntry(_key.KeyId, _key, _algorithm, IsPostQuantum: false)];

        public IEnumerable<SecurityKey> ResolveValidationKeys(string? kid, string? algorithm)
        {
            if (string.Equals(kid, _key.KeyId, StringComparison.Ordinal) &&
                string.Equals(algorithm, _algorithm, StringComparison.Ordinal))
            {
                return [_key];
            }

            return [];
        }
    }

    private sealed class TrackingHmacCryptoProvider : ICryptoProvider
    {
        public int SignCount { get; private set; }

        public int VerifyCount { get; private set; }

        public bool IsSupportedAlgorithm(string algorithm, params object[] args) =>
            string.Equals(algorithm, JwtAlgorithmNames.HS256, StringComparison.Ordinal) &&
            args.Length > 0 &&
            args[0] is SymmetricSecurityKey;

#pragma warning disable IDISP005, IDISP007 // ICryptoProvider contract returns created providers and disposes them on Release
        public object Create(string algorithm, params object[] args)
        {
            var key = (SecurityKey)args[0];
            var willCreateSignatures = args.Length > 1 && args[1] is bool b && b;
            if (willCreateSignatures)
            {
                SignCount++;
            }
            else
            {
                VerifyCount++;
            }

            return new SymmetricSignatureProvider(key, algorithm, willCreateSignatures);
        }

        public void Release(object cryptoInstance)
        {
            if (cryptoInstance is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
#pragma warning restore IDISP005, IDISP007
    }

    private sealed class TrackingDisposable : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}

#pragma warning restore SYSLIB5006
