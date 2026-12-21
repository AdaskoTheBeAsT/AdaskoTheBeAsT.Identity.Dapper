using System.Security.Claims;
using System.Security.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Revocation;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;
using Xunit;
using MSOptions = Microsoft.Extensions.Options.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

public sealed class OpaqueTokenAndValidationPipelineCoverageTests
{
    [Fact]
    public async Task InMemoryOpaqueAccessTokenStoreCoversGuardClausesCapacityEvictionAndQueueCompactionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new AdjustableTimeProvider();
        var now = clock.GetUtcNow();

        FluentActions.Invoking(() => new InMemoryOpaqueAccessTokenStore(
                clock,
                MSOptions.Create(new IdentityJwtValidationOptions { InMemoryOpaqueAccessTokenCapacity = 0 })))
            .Should().Throw<ArgumentOutOfRangeException>();

        var store = new InMemoryOpaqueAccessTokenStore(
            clock,
            MSOptions.Create(new IdentityJwtValidationOptions { InMemoryOpaqueAccessTokenCapacity = 2 }));

        (await store.FindByHashAsync(" ", ct)).Should().BeNull();
        (await store.RevokeByJwtIdAsync(" ", now, "reason", ct)).Should().BeFalse();
        (await store.RevokeSessionAsync(" ", now, "reason", ct)).Should().Be(0);
        (await store.RevokeAllUserTokensAsync(" ", now, "reason", ct)).Should().Be(0);
        (await store.PruneExpiredAsync(0, ct)).Should().Be(0);

        await store.StoreAsync(CreateRecord("hash-1", "jti-1", now, now.AddMinutes(10)), ct);
        await store.StoreAsync(CreateRecord("hash-2", "jti-2", now, now.AddMinutes(10)), ct);
        await store.StoreAsync(CreateRecord("hash-3", "jti-3", now, now.AddMinutes(10)), ct);

        (await store.FindByHashAsync("hash-1", ct)).Should().BeNull();
        (await store.FindByHashAsync("hash-2", ct)).Should().NotBeNull();
        (await store.FindByHashAsync("hash-3", ct)).Should().NotBeNull();

        // Repeated expiry updates push stale entries past 2 * capacity, triggering priority-queue compaction.
        for (var i = 1; i <= 6; i++)
        {
            await store.StoreAsync(CreateRecord("hash-2", "jti-2", now, now.AddMinutes(10 + i)), ct);
        }

        var updated = await store.FindByHashAsync("hash-2", ct);
        updated.Should().NotBeNull();
        updated.ExpiresAtUtc.Should().Be(now.AddMinutes(16));
    }

    [Fact]
    public async Task DistributedCacheOpaqueAccessTokenStoreCoversNoOpSecondaryIndexAndPruneMethodsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new AdjustableTimeProvider();
        var cache = new MemoryDistributedCache(MSOptions.Create(new MemoryDistributedCacheOptions()));
        var store = new DistributedCacheOpaqueAccessTokenStore(cache, clock);
        var now = clock.GetUtcNow();

        (await store.RevokeSessionAsync("sess-1", now, "logout", ct)).Should().Be(0);
        (await store.RevokeAllUserTokensAsync("user-1", now, "compromise", ct)).Should().Be(0);
        (await store.PruneExpiredAsync(100, ct)).Should().Be(0);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await FluentActions.Awaiting(() => store.RevokeSessionAsync("sess-1", now, "logout", cts.Token))
            .Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => store.RevokeAllUserTokensAsync("user-1", now, "compromise", cts.Token))
            .Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => store.PruneExpiredAsync(100, cts.Token))
            .Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task OpaqueAccessTokenHandlerRejectsNotYetValidAndInvalidIssuerTokensAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new AdjustableTimeProvider();
        var now = clock.GetUtcNow();
        var options = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            TokenHashKey = new string('t', 32),
            OpaqueAccessTokenPrefix = "oat_",
        };
        var hasher = new HmacTokenSecretHasher(options);
        var store = new InMemoryOpaqueAccessTokenStore(clock, MSOptions.Create(options));
        var handler = new OpaqueAccessTokenHandler(MSOptions.Create(options), hasher, store, clock);

        const string futureRaw = "oat_future_token_value";
        await store.StoreAsync(
            CreateRecord(hasher.HashToken(futureRaw).HashHex, "jti-future", now.AddMinutes(5), now.AddMinutes(20)),
            ct);
        var futureResult = await handler.ValidateTokenAsync(
            futureRaw,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = "https://auth.example.test",
                ValidateAudience = true,
                ValidAudience = "https://api.example.test",
                ClockSkew = TimeSpan.FromSeconds(10),
            });
        futureResult.IsValid.Should().BeFalse();
        futureResult.Exception.Should().BeOfType<SecurityTokenNotYetValidException>();

        const string badIssuerRaw = "oat_bad_issuer_value";
        await store.StoreAsync(
            CreateRecord(hasher.HashToken(badIssuerRaw).HashHex, "jti-iss", now, now.AddMinutes(10), issuer: "https://other.example.test"),
            ct);
        var badIssuerResult = await handler.ValidateTokenAsync(
            badIssuerRaw,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = "https://auth.example.test",
                ValidateAudience = false,
            });
        badIssuerResult.IsValid.Should().BeFalse();
        badIssuerResult.Exception.Should().BeOfType<SecurityTokenInvalidIssuerException>();
    }

    [Fact]
    public async Task OpaqueAccessTokenHandlerHandlesInvalidAndSingularValidAudienceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new AdjustableTimeProvider();
        var now = clock.GetUtcNow();
        var options = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            TokenHashKey = new string('t', 32),
            OpaqueAccessTokenPrefix = "oat_",
        };
        var hasher = new HmacTokenSecretHasher(options);
        var store = new InMemoryOpaqueAccessTokenStore(clock, MSOptions.Create(options));
        var handler = new OpaqueAccessTokenHandler(MSOptions.Create(options), hasher, store, clock);

        const string emptyAudRaw = "oat_empty_aud_value";
        await store.StoreAsync(
            CreateRecord(hasher.HashToken(emptyAudRaw).HashHex, "jti-noaud", now, now.AddMinutes(10), audiences: []),
            ct);
        var emptyAudResult = await handler.ValidateTokenAsync(
            emptyAudRaw,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = "https://auth.example.test",
                ValidateAudience = true,
                ValidAudience = "https://api.example.test",
            });
        emptyAudResult.IsValid.Should().BeFalse();
        emptyAudResult.Exception.Should().BeOfType<SecurityTokenInvalidAudienceException>();

        const string singularAudRaw = "oat_singular_aud_value";
        await store.StoreAsync(
            CreateRecord(hasher.HashToken(singularAudRaw).HashHex, "jti-aud", now, now.AddMinutes(10)),
            ct);
        var validResult = await handler.ValidateTokenAsync(
            singularAudRaw,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = "https://auth.example.test",
                ValidateAudience = true,
                ValidAudience = "https://api.example.test",
            });
        validResult.IsValid.Should().BeTrue();
        var opaqueToken = validResult.SecurityToken.Should().BeOfType<OpaqueSecurityToken>().Subject;
        opaqueToken.SecurityKey.Should().BeNull();
    }

    [Fact]
    public async Task JwtBearerPostConfigureCoversThreeArgCtorSchemeMismatchRawJwtResolverAndMissingOpaqueDepsAsync()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var validationOptions = CreateEcdsaValidationOptions(ecdsa);

        using var keysProvider = new DefaultJwtValidationKeysProvider(MSOptions.Create(validationOptions));
        var clock = new AdjustableTimeProvider();
        var postConfigure = new JwtBearerValidationPostConfigureOptions(
            MSOptions.Create(validationOptions),
            keysProvider,
            clock);

        var ignoredOptions = new JwtBearerOptions();
        postConfigure.PostConfigure("DifferentScheme", ignoredOptions);
        ignoredOptions.TokenValidationParameters.IssuerSigningKeyResolver.Should().BeNull();

        var bearerOptions = new JwtBearerOptions();
        postConfigure.PostConfigure(JwtBearerDefaults.AuthenticationScheme, bearerOptions);

        var issuerOptions = new IdentityJwtOptions
        {
            Issuer = "https://auth.example.test",
            TokenHashKey = new string('p', 32),
        };
        issuerOptions.Audiences.Add("https://api.example.test");
        issuerOptions.SigningKeys.Add(validationOptions.SigningKeys[0]);
        using var signingProvider = new DefaultJwtSigningCredentialsProvider(MSOptions.Create(issuerOptions));
        var generator = new JwtTokenGenerator(MSOptions.Create(issuerOptions), signingProvider, clock);
        var issued = await generator.GenerateAccessTokenAsync(
            new JwtTokenDescriptorContext("u-1", "s-1", ["pwd"], []),
            TestContext.Current.CancellationToken);

        var resolver = bearerOptions.TokenValidationParameters.IssuerSigningKeyResolver;
        resolver.Should().NotBeNull();
        resolver(issued.AccessToken, securityToken: null, kid: "ec-1", bearerOptions.TokenValidationParameters)
            .Should().ContainSingle();
        resolver("not-a-jwt", securityToken: null, kid: "ec-1", bearerOptions.TokenValidationParameters)
            .Should().BeEmpty();

        var opaqueMissingDepsOptions = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly,
        };
        opaqueMissingDepsOptions.Audiences.Add("https://api.example.test");
        var opaquePostConfigure = new JwtBearerValidationPostConfigureOptions(
            MSOptions.Create(opaqueMissingDepsOptions),
            keysProvider,
            clock);
        FluentActions.Invoking(() => opaquePostConfigure.PostConfigure(JwtBearerDefaults.AuthenticationScheme, new JwtBearerOptions()))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*ITokenSecretHasher and IOpaqueAccessTokenStore*");
    }

    [Fact]
    public async Task JwtBearerPostConfigureCoversChallengeErrorSanitizationAndUnknownSecurityTokenAsync()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var validationOptions = CreateEcdsaValidationOptions(ecdsa);

        using var keysProvider = new DefaultJwtValidationKeysProvider(MSOptions.Create(validationOptions));
        var clock = new AdjustableTimeProvider();
        var postConfigure = new JwtBearerValidationPostConfigureOptions(
            MSOptions.Create(validationOptions),
            keysProvider,
            clock);
        var bearerOptions = new JwtBearerOptions();
        postConfigure.PostConfigure(JwtBearerDefaults.AuthenticationScheme, bearerOptions);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddProblemDetails();
        services.AddSingleton<ITokenRevocationStore>(new InMemoryTokenRevocationStore(clock));
        await using var sp = services.BuildServiceProvider();
        var scheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, displayName: null, typeof(JwtBearerHandler));

        await using var bodyNullError = new MemoryStream();
        var nullErrorHttp = new DefaultHttpContext { RequestServices = sp };
        nullErrorHttp.Response.Body = bodyNullError;
        var nullErrorChallenge = new JwtBearerChallengeContext(nullErrorHttp, scheme, bearerOptions, new AuthenticationProperties())
        {
            Error = null,
            AuthenticateFailure = new SecurityTokenValidationException("invalid"),
        };
        await bearerOptions.Events.OnChallenge(nullErrorChallenge);
        nullErrorHttp.Response.Headers[HeaderNames.WWWAuthenticate].ToString().Should().Contain("error=\"invalid_token\"");

        await using var bodyUnsafeError = new MemoryStream();
        var unsafeErrorHttp = new DefaultHttpContext { RequestServices = sp };
        unsafeErrorHttp.Response.Body = bodyUnsafeError;
        var unsafeErrorChallenge = new JwtBearerChallengeContext(unsafeErrorHttp, scheme, bearerOptions, new AuthenticationProperties())
        {
            Error = "bad error\r\nheader",
            AuthenticateFailure = new SecurityTokenValidationException("invalid"),
        };
        await bearerOptions.Events.OnChallenge(unsafeErrorChallenge);
        unsafeErrorHttp.Response.Headers[HeaderNames.WWWAuthenticate].ToString().Should().Contain("error=\"invalid_token\"");

        var validatedHttp = new DefaultHttpContext { RequestServices = sp };
        var validatedContext = new TokenValidatedContext(validatedHttp, scheme, bearerOptions)
        {
            SecurityToken = new StubSecurityToken(),
            Principal = new ClaimsPrincipal(new ClaimsIdentity()),
        };
        await bearerOptions.Events.OnTokenValidated(validatedContext);
        validatedContext.Result.Should().BeNull();
    }

    private static IdentityJwtValidationOptions CreateEcdsaValidationOptions(ECDsa ecdsa)
    {
        var options = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenValidationMode = AccessTokenValidationMode.JwtOnly,
            TokenHashKey = new string('p', 32),
        };
        options.Audiences.Add("https://api.example.test");
        options.SigningKeys.Add(new EcdsaSigningKey
        {
            Kid = "ec-1",
            Algorithm = EcdsaSigningAlgorithm.ES256,
            Pem = ecdsa.ExportECPrivateKeyPem(),
            IsActiveSigningKey = true,
        });
        return options;
    }

    private static OpaqueAccessTokenRecord CreateRecord(
        string tokenHash,
        string jwtId,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        string issuer = "https://auth.example.test",
        IReadOnlyList<string>? audiences = null) =>
        new(
            Guid.NewGuid(),
            tokenHash,
            "hmac-sha256:default",
            jwtId,
            "sess-1",
            "user-1",
            issuer,
            audiences ?? ["https://api.example.test"],
            ["pwd"],
            [],
            issuedAtUtc,
            expiresAtUtc,
            RevokedAtUtc: null,
            RevocationReason: null);
}
