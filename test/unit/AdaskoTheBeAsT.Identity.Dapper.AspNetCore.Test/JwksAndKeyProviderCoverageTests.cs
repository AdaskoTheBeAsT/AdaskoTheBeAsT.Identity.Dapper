using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using AwesomeAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using MSOptions = Microsoft.Extensions.Options.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

#pragma warning disable SYSLIB5006 // MLDsa / CertificateRequest(MLDsa) experimental diagnostic

public sealed class JwksAndKeyProviderCoverageTests
{
    [Fact]
    public void JwksProviderCoversX509RsaRawJwksX5cUnsupportedFilterAndCustomKeys()
    {
        using var rsa = RSA.Create(2048);
        var rsaCertReq = new CertificateRequest("CN=jwks-rsa-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var rsaCert = rsaCertReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));

        var rsaJwkWithX5c = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(rsa));
        rsaJwkWithX5c.X5c.Add(Convert.ToBase64String(rsaCert.RawData));

        var entries = new JwtValidationKeyEntry[]
        {
            new("x509-rsa", new X509SecurityKey(rsaCert), JwtAlgorithmNames.RS256, IsPostQuantum: false),
            new("jwk-rsa", rsaJwkWithX5c, JwtAlgorithmNames.PS256, IsPostQuantum: false),
            new("jwk-oct", new JsonWebKey { Kty = JsonWebAlgorithmsKeyTypes.Octet, K = "secret" }, JwtAlgorithmNames.HS256, IsPostQuantum: false),
            new("jwk-empty", new JsonWebKey { Kty = string.Empty }, JwtAlgorithmNames.ES256, IsPostQuantum: false),
        };

        var provider = new DefaultJwtJwksProvider(new StubValidationKeysProvider(entries));

        FluentActions.Invoking(() => provider.GetJwks((JwksKeyFilter)999))
            .Should().Throw<ArgumentOutOfRangeException>();

        var jwks = provider.GetJwks(JwksKeyFilter.All);
        jwks.Keys.Should().HaveCount(2);
        jwks.Keys.Select(k => k.Kid).Should().BeEquivalentTo("x509-rsa", "jwk-rsa");

        var json = provider.GetJwksJson(JwksKeyFilter.All);
        using var doc = JsonDocument.Parse(json);
        var keysElement = doc.RootElement.GetProperty("keys");
        keysElement.GetArrayLength().Should().Be(2);

        var foundRsaJwk = false;
        for (var i = 0; i < keysElement.GetArrayLength(); i++)
        {
            var item = keysElement[i];
            if (string.Equals(item.GetProperty("kid").GetString(), "jwk-rsa", StringComparison.Ordinal))
            {
                foundRsaJwk = true;
                item.GetProperty("x5c").GetArrayLength().Should().Be(1);
                item.TryGetProperty("d", out _).Should().BeFalse();
            }
        }

        foundRsaJwk.Should().BeTrue();

        var customProvider = new DefaultJwtJwksProvider(new StubValidationKeysProvider(
        [
            new JwtValidationKeyEntry("custom", new StubCustomSecurityKey { KeyId = "custom" }, "CUSTOM", IsPostQuantum: false),
        ]));
        FluentActions.Invoking(() => customProvider.GetJwks(JwksKeyFilter.All))
            .Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void JwksProviderCoversX509MlDsaCertificateExport()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        using var mldsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var mlCertReq = new CertificateRequest("CN=jwks-mldsa-test", mldsa);
        using var mlCert = mlCertReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));

        var provider = new DefaultJwtJwksProvider(new StubValidationKeysProvider(
        [
            new JwtValidationKeyEntry("x509-mldsa", new X509SecurityKey(mlCert), JwtAlgorithmNames.MLDsa65, IsPostQuantum: true),
        ]));

        var jwks = provider.GetJwks(JwksKeyFilter.PostQuantumOnly);
        var entry = jwks.Keys.Should().ContainSingle().Subject;
        entry.Kid.Should().Be("x509-mldsa");
        entry.Kty.Should().Be(JsonWebAlgorithmsKeyTypes.Akp);
        entry.Pub.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void SigningCredentialsProviderHandlesMissingActiveKeyAndDoubleDispose()
    {
        var noActiveOptions = new IdentityJwtOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenFormat = AccessTokenFormat.Jwt,
        };
        FluentActions.Invoking(() => new DefaultJwtSigningCredentialsProvider(MSOptions.Create(noActiveOptions)))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*No active JwtSigningKey*");

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var validSigningOptions = new IdentityJwtOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenFormat = AccessTokenFormat.Jwt,
        };
        validSigningOptions.SigningKeys.Add(new EcdsaSigningKey
        {
            Kid = "ec-1",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            Pem = ecdsa.ExportECPrivateKeyPem(),
            IsActiveSigningKey = true,
        });

#pragma warning disable IDISP016, IDISP017 // Intentionally verifies idempotent Dispose and post-dispose ObjectDisposedException
        var signingProvider = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(validSigningOptions));
        signingProvider.GetSigningCredentials().Kid.Should().Be("ec-1");
        signingProvider.Dispose();
        signingProvider.Dispose();
        FluentActions.Invoking(() => signingProvider.GetSigningCredentials())
            .Should().Throw<ObjectDisposedException>();
#pragma warning restore IDISP016, IDISP017
    }

    [Fact]
    public void ValidationKeysProviderHandlesMissingKeysPartialFailureNullAlgorithmAndDoubleDispose()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var emptyValidationOptions = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenValidationMode = AccessTokenValidationMode.JwtOnly,
        };
        FluentActions.Invoking(() => new DefaultJwtValidationKeysProvider(MSOptions.Create(emptyValidationOptions)))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*At least one JwtSigningKey*");

        var partiallyInvalidValidationOptions = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
        };
        partiallyInvalidValidationOptions.SigningKeys.Add(new EcdsaSigningKey
        {
            Kid = "ec-ok",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            Pem = ecdsa.ExportSubjectPublicKeyInfoPem(),
            IsActiveSigningKey = false,
        });
        partiallyInvalidValidationOptions.SigningKeys.Add(new RsaSigningKey { Kid = "rsa-broken" });
        FluentActions.Invoking(() => new DefaultJwtValidationKeysProvider(MSOptions.Create(partiallyInvalidValidationOptions)))
            .Should().Throw<InvalidOperationException>();

        var validValidationOptions = new IdentityJwtValidationOptions { Issuer = "https://auth.example.test" };
        validValidationOptions.SigningKeys.Add(new EcdsaSigningKey
        {
            Kid = "ec-ok",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            Pem = ecdsa.ExportSubjectPublicKeyInfoPem(),
            IsActiveSigningKey = false,
        });

#pragma warning disable IDISP016, IDISP017 // Intentionally verifies idempotent Dispose
        var validationProvider = new DefaultJwtValidationKeysProvider(MSOptions.Create(validValidationOptions));
        validationProvider.ResolveValidationKeys("ec-ok", algorithm: null).Should().BeEmpty();
        validationProvider.ResolveValidationKeys("ec-ok", algorithm: " ").Should().BeEmpty();
        validationProvider.Dispose();
        validationProvider.Dispose();
#pragma warning restore IDISP016, IDISP017
    }

    [Fact]
    public void HmacTokenSecretHasherHandlesUnsupportedAlgorithmBlankKeyIdAndAllAlgorithmPrefixes()
    {
        FluentActions.Invoking(() => HmacTokenSecretHasher.FormatVersionedKeyId((TokenSecretHashAlgorithm)999, "k1"))
            .Should().Throw<ArgumentOutOfRangeException>();

        var options = new IdentityJwtValidationOptions
        {
            TokenHashAlgorithm = TokenSecretHashAlgorithm.HmacSha256,
            TokenHashKeyId = "custom:legacy-id",
            TokenHashKey = new string('k', 32),
        };
        var hasher = new HmacTokenSecretHasher(options);
        var token = hasher.GenerateOpaqueToken();
        var hashed = hasher.HashToken(token);

        hasher.VerifyToken(token, hashed.HashHex, keyId: string.Empty).Should().BeFalse();
        hasher.VerifyToken(token, hashed.HashHex, "hmac-sha256:missing").Should().BeFalse();
        hasher.VerifyToken(token, hashed.HashHex, "hmac-sha384:missing").Should().BeFalse();
        hasher.VerifyToken(token, hashed.HashHex, "hmac-sha512:missing").Should().BeFalse();
        hasher.VerifyToken(token, hashed.HashHex, "hmac-sha3-256:missing").Should().BeFalse();
        hasher.VerifyToken(token, hashed.HashHex, "hmac-sha3-384:missing").Should().BeFalse();
        hasher.VerifyToken(token, hashed.HashHex, "hmac-sha3-512:missing").Should().BeFalse();

        // Unknown prefix before ':' falls back to legacy logical key lookup.
        hasher.VerifyToken(token, hashed.HashHex, "custom:legacy-id").Should().BeTrue();
    }

    [Fact]
    public void JwtTokenGeneratorValidatesContextIdsAndEmitsMultipleAudiences()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var options = new IdentityJwtOptions
        {
            Issuer = "https://auth.example.test",
            TokenHashKey = new string('h', 32),
        };
        options.Audiences.Add("https://api-a.example.test");
        options.Audiences.Add("https://api-b.example.test");
        options.SigningKeys.Add(new EcdsaSigningKey
        {
            Kid = "ec-multi-aud",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            Pem = ecdsa.ExportECPrivateKeyPem(),
            IsActiveSigningKey = true,
        });

        using var signingProvider = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(options));
        var generator = new JwtTokenGenerator(MSOptions.Create(options), signingProvider, new AdjustableTimeProvider());

        FluentActions.Invoking(() => generator.GenerateAccessToken(new JwtTokenDescriptorContext(" ", "sess-1", ["pwd"], [])))
            .Should().Throw<ArgumentException>()
            .WithMessage("*UserId*");

        FluentActions.Invoking(() => generator.GenerateAccessToken(new JwtTokenDescriptorContext("user-1", " ", ["pwd"], [])))
            .Should().Throw<ArgumentException>()
            .WithMessage("*SessionId*");

        var issued = generator.GenerateAccessToken(new JwtTokenDescriptorContext("user-1", "sess-1", ["pwd"], [new Claim("scope", "read")]));
        var parsed = new JsonWebTokenHandler().ReadJsonWebToken(issued.AccessToken);
        parsed.Audiences.Should().BeEquivalentTo("https://api-a.example.test", "https://api-b.example.test");
    }
}
