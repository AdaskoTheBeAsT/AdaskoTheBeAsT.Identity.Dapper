using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;
using AwesomeAssertions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

#pragma warning disable SYSLIB5006 // MLDsa / CertificateRequest(MLDsa) experimental diagnostic

public sealed class SigningKeyEdgeCaseCoverageTests
{
    [Fact]
    public void MlDsaSigningKeyRejectsUnsupportedAlgorithmAndConflictingSources()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        using var mldsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var seed = mldsa.ExportMLDsaPrivateSeed();
        var seedB64 = Base64UrlEncoder.Encode(seed);
        var pub = mldsa.ExportMLDsaPublicKey();
        var pubB64 = Base64UrlEncoder.Encode(pub);
        var pem = mldsa.ExportPkcs8PrivateKeyPem();

        var invalidAlgKey = new MlDsaSigningKey
        {
            Kid = "ml-bad-alg",
            Algorithm = (MlDsaSigningAlgorithm)999,
            Pem = pem,
        };
        invalidAlgKey.AlgorithmName.Should().Be("999");
        FluentActions.Invoking(() => invalidAlgKey.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Unsupported ML-DSA algorithm*");

        var missingSource = new MlDsaSigningKey { Kid = "ml-empty" };
        FluentActions.Invoking(() => missingSource.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*requires Pem*");

        var multiSource = new MlDsaSigningKey { Kid = "ml-multi", Pem = pem, PrivateSeed = seed };
        FluentActions.Invoking(() => multiSource.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*exactly one key material source*");

        var bothSeeds = new MlDsaSigningKey { Kid = "ml-both-seeds", PrivateSeed = seed, PrivateSeedBase64Url = seedB64 };
        FluentActions.Invoking(() => bothSeeds.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*PrivateSeed and PrivateSeedBase64Url*");

        var bothPubs = new MlDsaSigningKey { Kid = "ml-both-pubs", PublicKey = pub, PublicKeyBase64Url = pubB64 };
        FluentActions.Invoking(() => bothPubs.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*PublicKey and PublicKeyBase64Url*");
    }

    [Fact]
    public void MlDsaSigningKeyRejectsConflictingJwksPublicPemForSigningBadBase64UrlAndInvalidPublicKeyLength()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        using var mldsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var pubB64 = Base64UrlEncoder.Encode(mldsa.ExportMLDsaPublicKey());
        var pubPem = mldsa.ExportSubjectPublicKeyInfoPem();

        var bothJwks = new MlDsaSigningKey
        {
            Kid = "ml-both-jwks",
            Jwk = new JsonWebKey { Kty = JsonWebAlgorithmsKeyTypes.Akp, Pub = pubB64 },
            JwkJson = "{\"kty\":\"AKP\"}",
        };
        FluentActions.Invoking(() => bothJwks.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Jwk and JwkJson*");

        var publicPemForSigning = new MlDsaSigningKey { Kid = "ml-pub-pem", Pem = pubPem };
        FluentActions.Invoking(() => publicPemForSigning.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*private ML-DSA key material*");

        var badBase64Url = new MlDsaSigningKey { Kid = "ml-bad-b64", PrivateSeedBase64Url = "not*valid*base64url!!!" };
        FluentActions.Invoking(() => badBase64Url.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*invalid base64url*");

        var badPubLen = new MlDsaSigningKey { Kid = "ml-bad-pub-len", PublicKey = new byte[10] };
        FluentActions.Invoking(() => badPubLen.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*public key*");
    }

    [Fact]
    public void MlDsaSigningKeySupportsExpandedPrivateKeyJwkAndRejectsInvalidPrivateJwks()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        using var mldsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        using var otherMlDsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var seedB64 = Base64UrlEncoder.Encode(mldsa.ExportMLDsaPrivateSeed());
        var expandedPrivB64 = Base64UrlEncoder.Encode(mldsa.ExportMLDsaPrivateKey());
        var pubB64 = Base64UrlEncoder.Encode(mldsa.ExportMLDsaPublicKey());
        var otherPubB64 = Base64UrlEncoder.Encode(otherMlDsa.ExportMLDsaPublicKey());

        var expandedJwkKey = new MlDsaSigningKey
        {
            Kid = "ml-expanded-priv",
            Algorithm = MlDsaSigningAlgorithm.MLDsa65,
            Jwk = new JsonWebKey
            {
                Kty = JsonWebAlgorithmsKeyTypes.Akp,
                Alg = JwtAlgorithmNames.MLDsa65,
                Pub = pubB64,
                Priv = expandedPrivB64,
            },
        };
        using (var materialized = expandedJwkKey.CreateSecurityKey(requirePrivateKey: true))
        {
            materialized.AlgorithmName.Should().Be(JwtAlgorithmNames.MLDsa65);
            materialized.Key.KeyId.Should().Be("ml-expanded-priv");
        }

        var pubOnlyJwkForSigning = new MlDsaSigningKey
        {
            Kid = "ml-jwk-pub-only",
            Jwk = new JsonWebKey { Kty = JsonWebAlgorithmsKeyTypes.Akp, Pub = pubB64 },
        };
        FluentActions.Invoking(() => pubOnlyJwkForSigning.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*'priv'*");

        var wrongPrivLen = new MlDsaSigningKey
        {
            Kid = "ml-jwk-priv-len",
            Jwk = new JsonWebKey { Kty = JsonWebAlgorithmsKeyTypes.Akp, Priv = Base64UrlEncoder.Encode(new byte[10]) },
        };
        FluentActions.Invoking(() => wrongPrivLen.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*invalid JWK 'priv' length*");

        var mismatchedPub = new MlDsaSigningKey
        {
            Kid = "ml-jwk-mismatch-pub",
            Jwk = new JsonWebKey { Kty = JsonWebAlgorithmsKeyTypes.Akp, Priv = seedB64, Pub = otherPubB64 },
        };
        FluentActions.Invoking(() => mismatchedPub.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*does not match*");
    }

    [Fact]
    public void MlDsaSigningKeyRejectsInvalidPublicJwksAndNonMlDsaCertificates()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        using var mldsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var pubB64 = Base64UrlEncoder.Encode(mldsa.ExportMLDsaPublicKey());

        var wrongKty = new MlDsaSigningKey
        {
            Kid = "ml-jwk-kty",
            Jwk = new JsonWebKey { Kty = JsonWebAlgorithmsKeyTypes.RSA },
        };
        FluentActions.Invoking(() => wrongKty.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*kty*AKP*");

        var wrongAlg = new MlDsaSigningKey
        {
            Kid = "ml-jwk-alg",
            Algorithm = MlDsaSigningAlgorithm.MLDsa65,
            Jwk = new JsonWebKey { Kty = JsonWebAlgorithmsKeyTypes.Akp, Alg = JwtAlgorithmNames.MLDsa44, Pub = pubB64 },
        };
        FluentActions.Invoking(() => wrongAlg.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*declares alg*");

        var missingPub = new MlDsaSigningKey
        {
            Kid = "ml-jwk-missing-pub",
            Jwk = new JsonWebKey { Kty = JsonWebAlgorithmsKeyTypes.Akp },
        };
        FluentActions.Invoking(() => missingPub.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*'pub'*");

        var wrongPubLen = new MlDsaSigningKey
        {
            Kid = "ml-jwk-wrong-pub-len",
            Jwk = new JsonWebKey
            {
                Kty = JsonWebAlgorithmsKeyTypes.Akp,
                Pub = Base64UrlEncoder.Encode(new byte[10]),
            },
        };
        FluentActions.Invoking(() => wrongPubLen.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*JWK 'pub'*");

        using var rsa = RSA.Create(2048);
        var rsaReq = new CertificateRequest("CN=rsa-not-mldsa", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var rsaCert = rsaReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        var wrongCertKey = new MlDsaSigningKey { Kid = "ml-wrong-cert", Certificate = rsaCert };

        FluentActions.Invoking(() => wrongCertKey.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*ML-DSA private key*");
        FluentActions.Invoking(() => wrongCertKey.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*ML-DSA public key*");
    }

    [Fact]
    public void RsaSigningKeyCoversCertificatesInvalidPemAndUnsupportedAlgorithm()
    {
        using var rsa = RSA.Create(2048);
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var rsaReq = new CertificateRequest("CN=rsa-signing-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var rsaFullCert = rsaReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        using var rsaPublicCert = X509CertificateLoader.LoadCertificate(rsaFullCert.RawData);

        var ecReq = new CertificateRequest("CN=ec-not-rsa", ecdsa, HashAlgorithmName.SHA384);
        using var ecCert = ecReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));

        var invalidAlg = new RsaSigningKey { Kid = "rsa-bad-alg", Algorithm = (RsaSigningAlgorithm)999, Pem = rsa.ExportRSAPrivateKeyPem() };
        invalidAlg.AlgorithmName.Should().Be("999");
        FluentActions.Invoking(() => invalidAlg.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Unsupported RSA algorithm*");

        var bothSources = new RsaSigningKey { Kid = "rsa-both", Pem = rsa.ExportRSAPrivateKeyPem(), Certificate = rsaFullCert };
        FluentActions.Invoking(() => bothSources.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*both Pem and Certificate*");

        var invalidPem = new RsaSigningKey { Kid = "rsa-bad-pem", Pem = "-----BEGIN PRIVATE KEY-----\nnot-valid\n-----END PRIVATE KEY-----" };
        FluentActions.Invoking(() => invalidPem.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<Exception>();

        var publicPemForSigning = new RsaSigningKey { Kid = "rsa-pub-pem", Pem = rsa.ExportSubjectPublicKeyInfoPem() };
        FluentActions.Invoking(() => publicPemForSigning.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<Exception>();

        var certSigner = new RsaSigningKey { Kid = "rsa-cert-priv", Certificate = rsaFullCert };
        using (var materialized = certSigner.CreateSecurityKey(requirePrivateKey: true))
        {
            materialized.Key.KeyId.Should().Be("rsa-cert-priv");
        }

        var certVerifier = new RsaSigningKey { Kid = "rsa-cert-pub", Certificate = rsaPublicCert };
        using (var materialized = certVerifier.CreateSecurityKey(requirePrivateKey: false))
        {
            materialized.Key.KeyId.Should().Be("rsa-cert-pub");
        }

        var wrongCert = new RsaSigningKey { Kid = "rsa-wrong-cert", Certificate = ecCert };
        FluentActions.Invoking(() => wrongCert.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*RSA private key*");
        FluentActions.Invoking(() => wrongCert.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*RSA public key*");
    }

    [Fact]
    public void EcdsaSigningKeyCoversCertificatesInvalidPemAndUnsupportedAlgorithm()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var rsa = RSA.Create(2048);
        var ecReq = new CertificateRequest("CN=ec-signing-test", ecdsa, HashAlgorithmName.SHA384);
        using var ecFullCert = ecReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        using var ecPublicCert = X509CertificateLoader.LoadCertificate(ecFullCert.RawData);

        var rsaReq = new CertificateRequest("CN=rsa-not-ec", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var rsaCert = rsaReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));

        var invalidAlg = new EcdsaSigningKey { Kid = "ec-bad-alg", Algorithm = (EcdsaSigningAlgorithm)999, Pem = ecdsa.ExportECPrivateKeyPem() };
        invalidAlg.AlgorithmName.Should().Be("999");
        FluentActions.Invoking(() => invalidAlg.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Unsupported ECDSA algorithm*");

        var bothSources = new EcdsaSigningKey { Kid = "ec-both", Pem = ecdsa.ExportECPrivateKeyPem(), Certificate = ecFullCert };
        FluentActions.Invoking(() => bothSources.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*both Pem and Certificate*");

        var invalidPem = new EcdsaSigningKey { Kid = "ec-bad-pem", Pem = "-----BEGIN PRIVATE KEY-----\nnot-valid\n-----END PRIVATE KEY-----" };
        FluentActions.Invoking(() => invalidPem.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<Exception>();

        var publicPemForSigning = new EcdsaSigningKey { Kid = "ec-pub-pem", Pem = ecdsa.ExportSubjectPublicKeyInfoPem() };
        FluentActions.Invoking(() => publicPemForSigning.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<Exception>();

        var certSigner = new EcdsaSigningKey { Kid = "ec-cert-priv", Certificate = ecFullCert };
        using (var materialized = certSigner.CreateSecurityKey(requirePrivateKey: true))
        {
            materialized.Key.KeyId.Should().Be("ec-cert-priv");
        }

        var certVerifier = new EcdsaSigningKey { Kid = "ec-cert-pub", Certificate = ecPublicCert };
        using (var materialized = certVerifier.CreateSecurityKey(requirePrivateKey: false))
        {
            materialized.Key.KeyId.Should().Be("ec-cert-pub");
        }

        var wrongCert = new EcdsaSigningKey { Kid = "ec-wrong-cert", Certificate = rsaCert };
        FluentActions.Invoking(() => wrongCert.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*ECDSA private key*");
        FluentActions.Invoking(() => wrongCert.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*ECDSA public key*");
    }

    [Fact]
    public void HmacAndCustomSigningKeysCoverValidationAndErrorPaths()
    {
        var rawBytes = RandomNumberGenerator.GetBytes(32);

        var badHmacAlg = new HmacSigningKey { Kid = "hs-bad", Algorithm = (HmacSigningAlgorithm)999, SymmetricKeyBytes = rawBytes };
        badHmacAlg.AlgorithmName.Should().Be("999");
        FluentActions.Invoking(() => badHmacAlg.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Unsupported HMAC algorithm*");

        var bothHmacSources = new HmacSigningKey
        {
            Kid = "hs-both",
            SymmetricKey = new string('k', 32),
            SymmetricKeyBytes = rawBytes,
        };
        FluentActions.Invoking(() => bothHmacSources.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*both SymmetricKey and SymmetricKeyBytes*");

        var validByteHmac = new HmacSigningKey { Kid = "hs-bytes", SymmetricKeyBytes = rawBytes };
        var hmacFailures = new List<string>();
        validByteHmac.Validate(requirePrivateKey: true, isDevelopment: false, hmacFailures);
        hmacFailures.Should().BeEmpty();

        var emptyKidKey = new HmacSigningKey { Kid = " ", SymmetricKeyBytes = rawBytes };
        var emptyKidFailures = new List<string>();
        emptyKidKey.Validate(requirePrivateKey: true, isDevelopment: true, emptyKidFailures);
        emptyKidFailures.Should().Contain("Every SigningKey must specify a non-empty Kid.");

        var customMissingAlg = new CustomSigningKey { Kid = "c-no-alg", SecurityKey = new SymmetricSecurityKey(rawBytes) };
        customMissingAlg.AlgorithmName.Should().BeEmpty();
        FluentActions.Invoking(() => customMissingAlg.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*non-empty Algorithm*");

        var customBoth = new CustomSigningKey
        {
            Kid = "c-both",
            Algorithm = JwtAlgorithmNames.HS256,
            SecurityKey = new SymmetricSecurityKey(rawBytes),
            KeyFactory = _ => new JwtMaterializedKey(new SymmetricSecurityKey(rawBytes), JwtAlgorithmNames.HS256),
        };
        customBoth.AlgorithmName.Should().Be(JwtAlgorithmNames.HS256);
        FluentActions.Invoking(() => customBoth.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*both SecurityKey and KeyFactory*");

        var customNeither = new CustomSigningKey { Kid = "c-neither", Algorithm = JwtAlgorithmNames.HS256 };
        FluentActions.Invoking(() => customNeither.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*requires SecurityKey or KeyFactory*");
    }

    [Fact]
    public void JwtMaterializedKeyDisposesOwnedResourcesOnce()
    {
        var rawBytes = RandomNumberGenerator.GetBytes(32);

#pragma warning disable CA2000, IDISP001, IDISP016, IDISP017 // Intentionally verifies idempotent disposal of owned resources
        var primaryProbe = new DisposableProbe();
        var secondaryProbe = new DisposableProbe();
        var materialized = new JwtMaterializedKey(
            new SymmetricSecurityKey(rawBytes) { KeyId = "k-disp" },
            JwtAlgorithmNames.HS256,
            primaryProbe,
            secondaryProbe);
        materialized.Dispose();
        materialized.Dispose();
#pragma warning restore CA2000, IDISP001, IDISP016, IDISP017

        primaryProbe.DisposeCount.Should().Be(1);
        secondaryProbe.DisposeCount.Should().Be(1);
    }

    [Theory]
    [InlineData("ML-DSA-44", typeof(MlDsaSigningKey), JwtAlgorithmNames.MLDsa44)]
    [InlineData("MLDsa44", typeof(MlDsaSigningKey), JwtAlgorithmNames.MLDsa44)]
    [InlineData("ML-DSA-65", typeof(MlDsaSigningKey), JwtAlgorithmNames.MLDsa65)]
    [InlineData("MLDsa65", typeof(MlDsaSigningKey), JwtAlgorithmNames.MLDsa65)]
    [InlineData("ML-DSA-87", typeof(MlDsaSigningKey), JwtAlgorithmNames.MLDsa87)]
    [InlineData("MLDsa87", typeof(MlDsaSigningKey), JwtAlgorithmNames.MLDsa87)]
    [InlineData("ES256", typeof(EcdsaSigningKey), JwtAlgorithmNames.ES256)]
    [InlineData("ES384", typeof(EcdsaSigningKey), JwtAlgorithmNames.ES384)]
    [InlineData("ES512", typeof(EcdsaSigningKey), JwtAlgorithmNames.ES512)]
    [InlineData("PS256", typeof(RsaSigningKey), JwtAlgorithmNames.PS256)]
    [InlineData("PS384", typeof(RsaSigningKey), JwtAlgorithmNames.PS384)]
    [InlineData("PS512", typeof(RsaSigningKey), JwtAlgorithmNames.PS512)]
    [InlineData("RS256", typeof(RsaSigningKey), JwtAlgorithmNames.RS256)]
    [InlineData("RS384", typeof(RsaSigningKey), JwtAlgorithmNames.RS384)]
    [InlineData("RS512", typeof(RsaSigningKey), JwtAlgorithmNames.RS512)]
    [InlineData("HS256", typeof(HmacSigningKey), JwtAlgorithmNames.HS256)]
    [InlineData("HS384", typeof(HmacSigningKey), JwtAlgorithmNames.HS384)]
    [InlineData("HS512", typeof(HmacSigningKey), JwtAlgorithmNames.HS512)]
    public void ConfigurationEntryMapsAllSupportedAlgorithms(
        string algorithm,
        Type expectedType,
        string expectedAlgorithmName)
    {
        var entry = new JwtSigningKeyConfigurationEntry
        {
            Kid = "cfg-key",
            Algorithm = algorithm,
            IsActiveSigningKey = false,
        };

        var mapped = entry.ToSigningKey();
        mapped.Should().BeOfType(expectedType);
        mapped.AlgorithmName.Should().Be(expectedAlgorithmName);
        mapped.Kid.Should().Be("cfg-key");
        mapped.IsActiveSigningKey.Should().BeFalse();
    }

    [Fact]
    public void EcdsaSigningKeyDefaultsToEs384AndFailsClosedForDeprecatedEs256Signing()
    {
        new EcdsaSigningKey().Algorithm.Should().Be(EcdsaSigningAlgorithm.ES384);
        new JwtSigningKeyConfigurationEntry().Algorithm.Should().Be(JwtAlgorithmNames.ES384);

        using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var privatePem = p256.ExportECPrivateKeyPem();
        var publicPem = p256.ExportSubjectPublicKeyInfoPem();

#pragma warning disable CS0618 // Intentionally verifies fail-closed ES256 signing and retiring ES256 verification
        var blockedSigner = new EcdsaSigningKey
        {
            Kid = "es256-blocked",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            Pem = privatePem,
            IsActiveSigningKey = true,
        };
        FluentActions.Invoking(() => blockedSigner.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*deprecated algorithm 'ES256'*AllowDeprecatedAlgorithmForSigning*");

        var retiringVerifier = new EcdsaSigningKey
        {
            Kid = "es256-verify",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            Pem = publicPem,
            IsActiveSigningKey = false,
        };
        using (var verified = retiringVerifier.CreateSecurityKey(requirePrivateKey: false))
        {
            verified.AlgorithmName.Should().Be(JwtAlgorithmNames.ES256);
            verified.Key.KeyId.Should().Be("es256-verify");
        }

        var optedInSigner = new EcdsaSigningKey
        {
            Kid = "es256-optin",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            AllowDeprecatedAlgorithmForSigning = true,
            Pem = privatePem,
            IsActiveSigningKey = true,
        };
        using (var signed = optedInSigner.CreateSecurityKey(requirePrivateKey: true))
        {
            signed.AlgorithmName.Should().Be(JwtAlgorithmNames.ES256);
            signed.Key.KeyId.Should().Be("es256-optin");
        }
#pragma warning restore CS0618

        var configEntry = new JwtSigningKeyConfigurationEntry
        {
            Kid = "es256-cfg",
            Algorithm = JwtAlgorithmNames.ES256,
            AllowDeprecatedAlgorithmForSigning = true,
            Pem = privatePem,
            IsActiveSigningKey = true,
        };
        var mapped = configEntry.ToSigningKey().Should().BeOfType<EcdsaSigningKey>().Subject;
        mapped.AllowDeprecatedAlgorithmForSigning.Should().BeTrue();
        using var mappedKey = mapped.CreateSecurityKey(requirePrivateKey: true);
        mappedKey.AlgorithmName.Should().Be(JwtAlgorithmNames.ES256);
    }

    [Fact]
    public void EcdsaSigningKeyRejectsNonNistCurveWithMatchingKeySize()
    {
        using var brainpool384 = ECDsa.Create(ECCurve.NamedCurves.brainpoolP384r1);
        var privateKey = new EcdsaSigningKey
        {
            Kid = "bp-384-priv",
            Algorithm = EcdsaSigningAlgorithm.ES384,
            Pem = brainpool384.ExportECPrivateKeyPem(),
            IsActiveSigningKey = true,
        };
        FluentActions.Invoking(() => privateKey.CreateSecurityKey(requirePrivateKey: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*NIST P-384 curve (OID 1.3.132.0.34)*");

        var publicKey = new EcdsaSigningKey
        {
            Kid = "bp-384-pub",
            Algorithm = EcdsaSigningAlgorithm.ES384,
            Pem = brainpool384.ExportSubjectPublicKeyInfoPem(),
            IsActiveSigningKey = false,
        };
        FluentActions.Invoking(() => publicKey.CreateSecurityKey(requirePrivateKey: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*NIST P-384 curve (OID 1.3.132.0.34)*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("UNKNOWN-ALG")]
    public void ConfigurationEntryRejectsBlankOrUnsupportedAlgorithms(string algorithm)
    {
        var entry = new JwtSigningKeyConfigurationEntry { Kid = "cfg-bad", Algorithm = algorithm };
        FluentActions.Invoking(() => entry.ToSigningKey())
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Unsupported JWT signing key algorithm*");
    }
}
