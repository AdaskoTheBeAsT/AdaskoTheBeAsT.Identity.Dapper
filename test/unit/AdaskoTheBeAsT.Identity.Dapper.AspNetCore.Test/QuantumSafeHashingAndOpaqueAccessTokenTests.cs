using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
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
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using MSOptions = Microsoft.Extensions.Options.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

#if !NET11_0_OR_GREATER
#pragma warning disable SYSLIB5006 // MLDsa is experimental in .NET 10 and stabilized in .NET 11
#endif

public sealed class QuantumSafeHashingAndOpaqueAccessTokenTests
{
    [Theory]
    [InlineData(TokenSecretHashAlgorithm.HmacSha256, 32, 64, "hmac-sha256")]
    [InlineData(TokenSecretHashAlgorithm.HmacSha384, 48, 96, "hmac-sha384")]
    [InlineData(TokenSecretHashAlgorithm.HmacSha512, 64, 128, "hmac-sha512")]
    [InlineData(TokenSecretHashAlgorithm.HmacSha3_256, 32, 64, "hmac-sha3-256")]
    [InlineData(TokenSecretHashAlgorithm.HmacSha3_384, 48, 96, "hmac-sha3-384")]
    [InlineData(TokenSecretHashAlgorithm.HmacSha3_512, 64, 128, "hmac-sha3-512")]
    public void AllTokenSecretHashAlgorithmsProduceExpectedDigestLengthsVersionedKeyIdsAndEnforceMinKeyLength(
        TokenSecretHashAlgorithm algorithm,
        int minKeyBytes,
        int expectedHexLength,
        string expectedPrefix)
    {
        if (algorithm is TokenSecretHashAlgorithm.HmacSha3_256 or TokenSecretHashAlgorithm.HmacSha3_384 or TokenSecretHashAlgorithm.HmacSha3_512)
        {
            Assert.SkipUnless(HMACSHA3_256.IsSupported, "OS cryptographic provider does not support SHA-3 HMAC.");
        }

        var shortKeyOptions = CreateOpaqueReadyOptions(algorithm, new string('a', minKeyBytes - 1));
        new IdentityJwtValidationOptionsValidator().Validate(name: null, shortKeyOptions).Failed.Should().BeTrue();

        var validOptions = CreateOpaqueReadyOptions(algorithm, new string('k', minKeyBytes));
        validOptions.TokenHashKeyId = "rot-1";
        new IdentityJwtValidationOptionsValidator().Validate(name: null, validOptions).Succeeded.Should().BeTrue();

        var hasher = new HmacTokenSecretHasher(validOptions);
        var secret = hasher.GenerateOpaqueToken();
        var hashed = hasher.HashToken(secret);

        hashed.HashHex.Should().HaveLength(expectedHexLength);
        hashed.KeyId.Should().Be($"{expectedPrefix}:rot-1");
        hasher.VerifyToken(secret, hashed.HashHex, hashed.KeyId).Should().BeTrue();
        hasher.VerifyToken(secret + "x", hashed.HashHex, hashed.KeyId).Should().BeFalse();

        var otp = hasher.HashScopedCode("mfa:user-1", "123456");
        otp.HashHex.Should().HaveLength(expectedHexLength);
        otp.KeyId.Should().Be($"{expectedPrefix}:rot-1");
        hasher.VerifyScopedCode("mfa:user-1", "123456", otp.HashHex, otp.KeyId).Should().BeTrue();
        hasher.VerifyScopedCode("mfa:user-2", "123456", otp.HashHex, otp.KeyId).Should().BeFalse();
    }

    [Fact]
    public void TokenHashRotationSupportsAlgorithmUpgradeSameLogicalKeyIdAndLegacy5xBareKeyIds()
    {
        Assert.SkipUnless(HMACSHA3_256.IsSupported, "OS cryptographic provider does not support SHA-3 HMAC.");

        var oldKey = new string('1', 32);
        var newKey = new string('2', 32);

        var oldHasher = new HmacTokenSecretHasher(new IdentityJwtValidationOptions
        {
            TokenHashAlgorithm = TokenSecretHashAlgorithm.HmacSha256,
            TokenHashKeyId = "k1",
            TokenHashKey = oldKey,
        });

        var token = oldHasher.GenerateOpaqueToken();
        var oldHash = oldHasher.HashToken(token);
        oldHash.KeyId.Should().Be("hmac-sha256:k1");

        var rotatedOptions = new IdentityJwtValidationOptions
        {
            TokenHashAlgorithm = TokenSecretHashAlgorithm.HmacSha3_256,
            TokenHashKeyId = "k1",
            TokenHashKey = newKey,
        };
        rotatedOptions.PreviousTokenHashKeys.Add(new TokenHashKeyDescriptor
        {
            KeyId = "k1",
            Algorithm = TokenSecretHashAlgorithm.HmacSha256,
            Key = oldKey,
        });

        var rotatedHasher = new HmacTokenSecretHasher(rotatedOptions);
        var newHash = rotatedHasher.HashToken(token);
        newHash.KeyId.Should().Be("hmac-sha3-256:k1");
        newHash.HashHex.Should().NotBe(oldHash.HashHex);

        rotatedHasher.VerifyToken(token, newHash.HashHex, newHash.KeyId).Should().BeTrue();
        rotatedHasher.VerifyToken(token, oldHash.HashHex, oldHash.KeyId).Should().BeTrue();

        // Legacy 5.x bare key ID resolves cleanly against the retained legacy key.
        rotatedHasher.VerifyToken(token, oldHash.HashHex, "k1").Should().BeTrue();

        // Tampered algorithm prefix must fail closed.
        rotatedHasher.VerifyToken(token, oldHash.HashHex, "hmac-sha512:k1").Should().BeFalse();

        var candidates = rotatedHasher.ComputeCandidateTokenHashes(token);
        candidates.Should().HaveCount(2);
        candidates.Select(c => c.KeyId).Should().BeEquivalentTo("hmac-sha3-256:k1", "hmac-sha256:k1");
    }

    [Fact]
    public void ConfigurableOpaqueTokenByteCountControlsEntropyAndValidatesMinimum()
    {
        var invalid = CreateOpaqueReadyOptions(TokenSecretHashAlgorithm.HmacSha256, new string('z', 32));
        invalid.OpaqueTokenByteCount = 15;
        new IdentityJwtValidationOptionsValidator().Validate(name: null, invalid).Failed.Should().BeTrue();

        var options48 = CreateOpaqueReadyOptions(TokenSecretHashAlgorithm.HmacSha256, new string('z', 32));
        options48.OpaqueTokenByteCount = 48;
        var hasher = new HmacTokenSecretHasher(options48);

        var defaultToken = hasher.GenerateOpaqueToken();
        Base64UrlEncoder.DecodeBytes(defaultToken).Should().HaveCount(48);

        var overrideToken = hasher.GenerateOpaqueToken(byteCount: 64);
        Base64UrlEncoder.DecodeBytes(overrideToken).Should().HaveCount(64);
    }

    [Fact]
    public async Task OpaqueAccessTokenModeSupportsFullLifecycleWithoutSigningKeysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var hashAlg = HMACSHA3_256.IsSupported ? TokenSecretHashAlgorithm.HmacSha3_256 : TokenSecretHashAlgorithm.HmacSha256;

        await using var harness = await JwtTestHostHarness.CreateAsync(
            configureOptions: options =>
            {
                options.SigningKeys.Clear();
                options.AccessTokenFormat = AccessTokenFormat.Opaque;
                options.TokenHashAlgorithm = hashAlg;
                options.OpaqueTokenByteCount = 40;
            });

        await harness.SeedUserAsync("opaque-user", "Strong!Pass123");

        var login = await LoginAsync(harness.Client, "opaque-user", "Strong!Pass123", ct);
        login.AccessToken.Should().StartWith("oat_");
        login.AccessToken.Split('.').Should().ContainSingle();
        (await SendBearerStatusAsync(harness.Client, login.AccessToken, ct)).Should().Be(HttpStatusCode.OK);

        await AssertOpaqueRefreshReplayCascadesAsync(harness.Client, login, ct);
        await AssertOpaqueRevokeAndExpiryAsync(harness, ct);
    }

    [Fact]
    public async Task HybridJwtOrOpaqueValidationModeAcceptsBothMlDsaJwtAndOpaqueAccessTokensAsync()
    {
        Assert.SkipUnless(MLDsa.IsSupported, "OS cryptographic provider does not support ML-DSA.");

        var ct = TestContext.Current.CancellationToken;
        using var mldsa = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa65);
        var time = new AdjustableTimeProvider();
        var tokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        var (pqcJwt, opaqueToken, sharedOpaqueStore) = await MintHybridTokensAsync(mldsa, tokenHashKey, time, ct);
        await using var app = await StartHybridResourceApiAsync(mldsa.ExportMLDsaPublicKey(), tokenHashKey, sharedOpaqueStore, time, ct);
        using var client = app.GetTestClient();

        (await SendBearerBodyAsync(client, pqcJwt.AccessToken, ct)).Should().Contain("jwt-user");
        (await SendBearerBodyAsync(client, opaqueToken.AccessToken, ct)).Should().Contain("opaque-user");
        (await SendBearerStatusAsync(client, "oat_nonexistent_token_value", ct)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DistributedCacheAndInMemoryOpaqueStoresPersistRevokeAndPruneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new AdjustableTimeProvider();
        var now = time.GetUtcNow();

        var cache = new MemoryDistributedCache(MSOptions.Create(new MemoryDistributedCacheOptions()));
        var distStore = new DistributedCacheOpaqueAccessTokenStore(cache, time);
        var record = new OpaqueAccessTokenRecord(
            Guid.NewGuid(),
            "dist-hash-1",
            "hmac-sha256:k1",
            "dist-jti-1",
            "dist-sess-1",
            "dist-user-1",
            JwtTestHostHarness.DefaultIssuer,
            [JwtTestHostHarness.DefaultAudience],
            ["pwd"],
            [new OpaqueAccessTokenClaim("sub", "dist-user-1")],
            now,
            now.AddMinutes(10));

        await distStore.StoreAsync(record, ct);
        (await distStore.FindByHashAsync("dist-hash-1", ct)).Should().NotBeNull();
        (await distStore.RevokeByJwtIdAsync("dist-jti-1", now, "logout", ct)).Should().BeTrue();
        ((await distStore.FindByHashAsync("dist-hash-1", ct))?.RevocationReason).Should().Be("logout");

        await distStore.StoreAsync(record with { Id = Guid.NewGuid(), TokenHash = "dist-expired", JwtId = "dist-jti-exp", ExpiresAtUtc = now.AddSeconds(-1) }, ct);
        (await distStore.FindByHashAsync("dist-expired", ct)).Should().BeNull();

        var memOptions = new IdentityJwtValidationOptions { InMemoryOpaqueAccessTokenCapacity = 4 };
        var memStore = new InMemoryOpaqueAccessTokenStore(time, MSOptions.Create(memOptions));
        await memStore.StoreAsync(record with { Id = Guid.NewGuid(), TokenHash = "m-exp", JwtId = "j-exp", ExpiresAtUtc = now.AddMinutes(1) }, ct);
        await memStore.StoreAsync(record with { Id = Guid.NewGuid(), TokenHash = "m-sess", JwtId = "j-sess", SessionId = "s-2", ExpiresAtUtc = now.AddMinutes(5) }, ct);
        await memStore.StoreAsync(record with { Id = Guid.NewGuid(), TokenHash = "m-user", JwtId = "j-user", SessionId = "s-3", UserId = "u-2", ExpiresAtUtc = now.AddMinutes(5) }, ct);
        (await memStore.RevokeSessionAsync("s-2", now, "session_revoke", ct)).Should().Be(1);
        ((await memStore.FindByHashAsync("m-sess", ct))?.RevocationReason).Should().Be("session_revoke");
        (await memStore.RevokeAllUserTokensAsync("u-2", now, "logout_all", ct)).Should().Be(1);
        ((await memStore.FindByHashAsync("m-user", ct))?.RevocationReason).Should().Be("logout_all");
        time.Advance(TimeSpan.FromMinutes(2));
        (await memStore.PruneExpiredAsync(10, ct)).Should().Be(1);
        (await memStore.FindByHashAsync("m-exp", ct)).Should().BeNull();
    }

    private static async Task<JwtLoginResponse> LoginAsync(
        HttpClient client,
        string userName,
        string password,
        CancellationToken ct)
    {
        using var resp = await client.PostAsJsonAsync(
            "/auth/login",
            new JwtLoginRequest { UserName = userName, Password = password },
            ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var login = await resp.Content.ReadFromJsonAsync<JwtLoginResponse>(ct);
        login.Should().NotBeNull();
        login.AccessToken.Should().NotBeNullOrWhiteSpace();
        return login;
    }

    private static async Task AssertOpaqueRefreshReplayCascadesAsync(
        HttpClient client,
        JwtLoginResponse initial,
        CancellationToken ct)
    {
        using var refreshResp = await client.PostAsJsonAsync(
            "/auth/refresh",
            new JwtRefreshRequest { RefreshToken = initial.RefreshToken! },
            ct);
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = await refreshResp.Content.ReadFromJsonAsync<JwtLoginResponse>(ct);
        rotated.Should().NotBeNull();
        rotated.AccessToken.Should().NotBeNullOrWhiteSpace();
        rotated.AccessToken.Should().StartWith("oat_");
        rotated.AccessToken.Should().NotBe(initial.AccessToken);
        (await SendBearerStatusAsync(client, rotated.AccessToken, ct)).Should().Be(HttpStatusCode.OK);

        using var replayResp = await client.PostAsJsonAsync(
            "/auth/refresh",
            new JwtRefreshRequest { RefreshToken = initial.RefreshToken! },
            ct);
        replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendBearerStatusAsync(client, rotated.AccessToken, ct)).Should().Be(HttpStatusCode.Unauthorized);
    }

    private static async Task AssertOpaqueRevokeAndExpiryAsync(
        JwtTestHostHarness harness,
        CancellationToken ct)
    {
        var login2 = await LoginAsync(harness.Client, "opaque-user", "Strong!Pass123", ct);
        (await SendBearerStatusAsync(harness.Client, login2.AccessToken!, ct)).Should().Be(HttpStatusCode.OK);

        using var revokeReq = new HttpRequestMessage(HttpMethod.Post, "/auth/revoke")
        {
            Content = JsonContent.Create(new JwtRevokeRequest { Scope = "Token" }),
        };
        revokeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login2.AccessToken);
        using var revokeResp = await harness.Client.SendAsync(revokeReq, ct);
        revokeResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SendBearerStatusAsync(harness.Client, login2.AccessToken!, ct)).Should().Be(HttpStatusCode.Unauthorized);

        var login3 = await LoginAsync(harness.Client, "opaque-user", "Strong!Pass123", ct);
        (await SendBearerStatusAsync(harness.Client, login3.AccessToken!, ct)).Should().Be(HttpStatusCode.OK);

        harness.TimeProvider.Advance(TimeSpan.FromMinutes(20));
        (await SendBearerStatusAsync(harness.Client, login3.AccessToken!, ct)).Should().Be(HttpStatusCode.Unauthorized);
    }

    private static async Task<(IssuedAccessToken PqcJwt, IssuedAccessToken OpaqueToken, InMemoryOpaqueAccessTokenStore Store)>
        MintHybridTokensAsync(
            MLDsa mldsa,
            string tokenHashKey,
            TimeProvider time,
            CancellationToken ct)
    {
        var issuerOptions = new IdentityJwtOptions
        {
            Issuer = JwtTestHostHarness.DefaultIssuer,
            TokenHashKey = tokenHashKey,
        };
        issuerOptions.Audiences.Add(JwtTestHostHarness.DefaultAudience);
        issuerOptions.SigningKeys.Add(new MlDsaSigningKey
        {
            Kid = "hybrid-pqc-1",
            Algorithm = MlDsaSigningAlgorithm.MLDsa65,
            PrivateSeed = mldsa.ExportMLDsaPrivateSeed(),
            IsActiveSigningKey = true,
        });

        using var signer = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(issuerOptions));
        var jwtGenerator = new JwtTokenGenerator(MSOptions.Create(issuerOptions), signer, time);
        var pqcJwt = await jwtGenerator.GenerateAccessTokenAsync(
            new JwtTokenDescriptorContext("jwt-user", "sess-jwt", ["pwd"], [new Claim("mode", "jwt")]),
            ct);

        var sharedOpaqueStore = new InMemoryOpaqueAccessTokenStore(time, MSOptions.Create<IdentityJwtValidationOptions>(issuerOptions));
        var hasher = new HmacTokenSecretHasher(issuerOptions);
        var opaqueGenerator = new OpaqueAccessTokenGenerator(MSOptions.Create(issuerOptions), hasher, sharedOpaqueStore, time);
        var opaqueToken = await opaqueGenerator.GenerateAccessTokenAsync(
            new JwtTokenDescriptorContext("opaque-user", "sess-opaque", ["pwd"], [new Claim("mode", "opaque")]),
            ct);

        return (pqcJwt, opaqueToken, sharedOpaqueStore);
    }

    private static async Task<WebApplication> StartHybridResourceApiAsync(
        byte[] mlDsaPublicKey,
        string tokenHashKey,
        IOpaqueAccessTokenStore sharedStore,
        TimeProvider time,
        CancellationToken ct)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(time);
        builder.Services.AddIdentityJwtValidation(v =>
        {
            v.Issuer = JwtTestHostHarness.DefaultIssuer;
            v.Audiences.Add(JwtTestHostHarness.DefaultAudience);
            v.AccessTokenValidationMode = AccessTokenValidationMode.JwtOrOpaque;
            v.TokenHashKey = tokenHashKey;
            v.SigningKeys.Add(new MlDsaSigningKey
            {
                Kid = "hybrid-pqc-1",
                Algorithm = MlDsaSigningAlgorithm.MLDsa65,
                PublicKey = mlDsaPublicKey,
                IsActiveSigningKey = false,
            });
        });
        builder.Services.Replace(ServiceDescriptor.Singleton(sharedStore));
        builder.Services.AddAuthorization();

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/resource/protected", (ClaimsPrincipal user) => Results.Ok(new
        {
            Sub = user.FindFirstValue("sub"),
            Mode = user.FindFirstValue("mode"),
        })).RequireAuthorization();
        await app.StartAsync(ct);
        return app;
    }

    private static IdentityJwtValidationOptions CreateOpaqueReadyOptions(
        TokenSecretHashAlgorithm algorithm,
        string hashKey)
    {
        var options = new IdentityJwtValidationOptions
        {
            Issuer = JwtTestHostHarness.DefaultIssuer,
            AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly,
            TokenHashAlgorithm = algorithm,
            TokenHashKey = hashKey,
        };
        options.Audiences.Add(JwtTestHostHarness.DefaultAudience);
        return options;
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

    private static async Task<string> SendBearerBodyAsync(
        HttpClient client,
        string bearerToken,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/resource/protected");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using var resp = await client.SendAsync(req, ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return await resp.Content.ReadAsStringAsync(ct);
    }
}

#if !NET11_0_OR_GREATER
#pragma warning restore SYSLIB5006
#endif
