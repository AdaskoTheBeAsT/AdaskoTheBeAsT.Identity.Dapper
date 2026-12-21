using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Mfa;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Models;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Revocation;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Services;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using AwesomeAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

public sealed class OptionsDiAndAuthServiceCoverageTests
{
    [Fact]
    public async Task IssuerBuilderExtensionsRegisterAllCustomProvidersStoresAndSyncValidationOptionsAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDistributedMemoryCache();
        services.AddSingleton<InMemoryUserStore>();
        services.AddSingleton<IUserStore<TestUser>>(sp => sp.GetRequiredService<InMemoryUserStore>());
        services.AddIdentityCore<TestUser>().AddSignInManager();

        var activeHashKey = new string('a', 32);
        var prevHashKey = new string('b', 48);

        var builder = services.AddIdentityJwtApi<TestUser>(o =>
        {
            o.Issuer = "https://auth.example.test";
            o.Audiences.Add("https://api.example.test");
            o.TokenHashKey = activeHashKey;
            o.AddPreviousTokenHashKey("prev-1", prevHashKey, TokenSecretHashAlgorithm.HmacSha384);
            o.ClaimKinds.AccessTokenClaimKinds.Add("Profile");
            o.ClaimKinds.TransformationClaimKinds.Add("Authorization");
        });

        builder
            .AddSigningCredentialsProvider<TestUser, StubSigningCredentialsProvider>()
            .AddValidationKeysProvider<TestUser, StubValidationKeysProvider>()
            .AddOpaqueAccessTokenStore<TestUser, StubOpaqueAccessTokenStore>()
            .AddDistributedCacheOpaqueAccessTokenStore()
            .AddClaimCatalogStore<TestUser, StubClaimCatalogStore>()
            .AddClaimsProvider<TestUser, StubClaimsProvider>()
            .AddMfaCodeSender<TestUser, CapturingMfaCodeSender>()
            .AddMfaRequirementPolicy<TestUser, StubMfaRequirementPolicy>();

        await using var sp = services.BuildServiceProvider();

        sp.GetRequiredService<IJwtSigningCredentialsProvider>().Should().BeOfType<StubSigningCredentialsProvider>();
        sp.GetRequiredService<IJwtValidationKeysProvider>().Should().BeOfType<StubValidationKeysProvider>();
        sp.GetRequiredService<IOpaqueAccessTokenStore>().Should().BeOfType<DistributedCacheOpaqueAccessTokenStore>();

        await using (var scope = sp.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<IJwtClaimCatalogStore>().Should().BeOfType<StubClaimCatalogStore>();
            scope.ServiceProvider.GetRequiredService<IJwtClaimsProvider<TestUser>>().Should().BeOfType<StubClaimsProvider>();
            scope.ServiceProvider.GetRequiredService<IMfaCodeSender<TestUser>>().Should().BeOfType<CapturingMfaCodeSender>();
            scope.ServiceProvider.GetRequiredService<IMfaRequirementPolicy<TestUser>>().Should().BeOfType<StubMfaRequirementPolicy>();
        }

        var monitor = sp.GetRequiredService<IOptionsMonitor<IdentityJwtValidationOptions>>();
        var defaultValidation = monitor.CurrentValue;
        defaultValidation.UseCustomKeyProviders.Should().BeTrue();
        defaultValidation.PreviousTokenHashKeys.Should().ContainSingle(k =>
            string.Equals(k.KeyId, "prev-1", StringComparison.Ordinal) &&
            k.Algorithm == TokenSecretHashAlgorithm.HmacSha384);
        defaultValidation.ClaimKinds.AccessTokenClaimKinds.Should().Contain("Profile");
        defaultValidation.ClaimKinds.TransformationClaimKinds.Should().Contain("Authorization");

        // Named validation options must not be overwritten by SyncValidationFromIssuerPostConfigureOptions.
        FluentActions.Invoking(() => monitor.Get("custom-named-scheme"))
            .Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public async Task ValidationBuilderExtensionsRegisterAllCustomProvidersAndStoresAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDistributedMemoryCache();

        var builder = services.AddIdentityJwtValidation(o =>
        {
            o.Issuer = "https://auth.example.test";
            o.Audiences.Add("https://api.example.test");
            o.TokenHashKey = new string('v', 32);
        });

        builder
            .AddValidationKeysProvider<StubValidationKeysProvider>()
            .AddOpaqueAccessTokenStore<StubOpaqueAccessTokenStore>()
            .AddDistributedCacheOpaqueAccessTokenStore()
            .AddClaimCatalogStore<StubClaimCatalogStore>()
            .AddDistributedCacheTokenRevocationStore();

        await using var sp = services.BuildServiceProvider();

        sp.GetRequiredService<IJwtValidationKeysProvider>().Should().BeOfType<StubValidationKeysProvider>();
        sp.GetRequiredService<IOpaqueAccessTokenStore>().Should().BeOfType<DistributedCacheOpaqueAccessTokenStore>();
        sp.GetRequiredService<ITokenRevocationStore>().Should().BeOfType<DistributedCacheTokenRevocationStore>();

        await using (var scope = sp.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<IJwtClaimCatalogStore>().Should().BeOfType<StubClaimCatalogStore>();
        }

        var opts = sp.GetRequiredService<IOptions<IdentityJwtValidationOptions>>().Value;
        opts.UseCustomKeyProviders.Should().BeTrue();
        opts.ClaimKinds.UseDistributedCache.Should().BeTrue();
    }

    [Fact]
    public void ValidationOptionsHelperAndValidatorRejectInvalidOpaqueAndKeySettings()
    {
        var options = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly,
            TokenHashKey = new string('k', 32),
            InMemoryOpaqueAccessTokenCapacity = 0,
            OpaqueAccessTokenPrefix = "bad.prefix",
        };
        options.Audiences.Add("https://api.example.test");

        FluentActions.Invoking(() => options.AddPreviousTokenHashKey(" ", new string('x', 32)))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => options.AddPreviousTokenHashKey("k1", " "))
            .Should().Throw<ArgumentException>();

        options.PreviousTokenHashKeys.Add(new TokenHashKeyDescriptor { KeyId = string.Empty, Key = new string('x', 32) });
        options.AddPreviousTokenHashKey("dup", new string('x', 32));
        options.AddPreviousTokenHashKey("dup", new string('y', 32));
        options.PreviousTokenHashKeys.Add(new TokenHashKeyDescriptor { KeyId = "short-key", Key = "short" });
        options.SigningKeys.Add(null!);

        var validator = new IdentityJwtValidationOptionsValidator();
        var result = validator.Validate(name: null, options);
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("InMemoryOpaqueAccessTokenCapacity", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("OpaqueAccessTokenPrefix", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("non-empty KeyId", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("Duplicate PreviousTokenHashKeys", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("short-key", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("cannot contain null entries", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidationOptionsValidatorRejectsWhitespacePrefixAndUnsupportedHashAlgorithms()
    {
        var validator = new IdentityJwtValidationOptionsValidator();

        var whitespacePrefix = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly,
            TokenHashKey = new string('k', 32),
            OpaqueAccessTokenPrefix = "bad prefix",
        };
        whitespacePrefix.Audiences.Add("https://api.example.test");
        validator.Validate(name: null, whitespacePrefix).Failed.Should().BeTrue();

        var unsupportedActiveAlg = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly,
            TokenHashAlgorithm = (TokenSecretHashAlgorithm)999,
            TokenHashKey = new string('k', 64),
        };
        unsupportedActiveAlg.Audiences.Add("https://api.example.test");
        FluentActions.Invoking(() => validator.Validate(name: null, unsupportedActiveAlg))
            .Should().Throw<ArgumentOutOfRangeException>();

        var unsupportedPrevAlg = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly,
            TokenHashKey = new string('k', 32),
        };
        unsupportedPrevAlg.Audiences.Add("https://api.example.test");
        unsupportedPrevAlg.PreviousTokenHashKeys.Add(new TokenHashKeyDescriptor
        {
            KeyId = "bad-alg",
            Key = new string('k', 64),
            Algorithm = (TokenSecretHashAlgorithm)999,
        });
        FluentActions.Invoking(() => validator.Validate(name: null, unsupportedPrevAlg))
            .Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task AuthServiceAndEndpointsCoverRevokeGuardsAndLockedOutLoginAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await JwtTestHostHarness.CreateAsync();

        await using (var scope = harness.Services.CreateAsyncScope())
        {
            var authService = scope.ServiceProvider.GetRequiredService<IIdentityJwtAuthenticationService<TestUser>>();
            var unauthResult = await authService.RevokeAsync(new ClaimsPrincipal(), request: null, ct);
            unauthResult.Succeeded.Should().BeFalse();
            unauthResult.Status.Should().Be(JwtOperationStatus.Unauthorized);
        }

        var user = await harness.SeedUserAsync("edge-user", "Secret123!", "edge-user@example.test");
        using var loginResp = await harness.Client.PostAsJsonAsync(
            "/auth/login",
            new JwtLoginRequest { UserName = "edge-user", Password = "Secret123!" },
            ct);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var login = await loginResp.Content.ReadFromJsonAsync<JwtLoginResponse>(ct);
        login.Should().NotBeNull();
        login.AccessToken.Should().NotBeNull();

        using var badScopeReq = new HttpRequestMessage(HttpMethod.Post, "/auth/revoke")
        {
            Content = JsonContent.Create(new JwtRevokeRequest { Scope = "NotAValidScope" }),
        };
        badScopeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        using var badScopeResp = await harness.Client.SendAsync(badScopeReq, ct);
        badScopeResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await using (var scope = harness.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
            await manager.SetLockoutEnabledAsync(user, enabled: true);
            await manager.SetLockoutEndDateAsync(user, harness.TimeProvider.GetUtcNow().AddHours(1));
        }

        using var lockedLoginResp = await harness.Client.PostAsJsonAsync(
            "/auth/login",
            new JwtLoginRequest { UserName = "edge-user", Password = "Secret123!" },
            ct);
        lockedLoginResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AuthServiceAndEndpointsRejectExceedingMaxMfaResendsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await JwtTestHostHarness.CreateAsync(configureOptions: o =>
        {
            o.Mfa.MaxResendCount = 1;
            o.Mfa.ResendCooldown = TimeSpan.Zero;
        });

        await harness.SeedUserAsync("resend-user", "Secret123!", "resend-user@example.test");
        var initialLogin = await LoginAsync(harness.Client, "resend-user", "Secret123!", ct);
        initialLogin.AccessToken.Should().NotBeNull();

        var recoveryCode = await EnrollAuthenticatorAsync(harness, initialLogin.AccessToken, ct);

        var mfaChallenge = await LoginAsync(harness.Client, "resend-user", "Secret123!", ct);
        mfaChallenge.MfaChallengeToken.Should().NotBeNull();

        using var mfaComplete = await harness.Client.PostAsJsonAsync(
            "/auth/login/mfa",
            new JwtMfaVerifyRequest
            {
                MfaChallengeToken = mfaChallenge.MfaChallengeToken,
                Method = "RecoveryCode",
                Code = recoveryCode,
            },
            ct);
        mfaComplete.StatusCode.Should().Be(HttpStatusCode.OK);
        var mfaSession = await mfaComplete.Content.ReadFromJsonAsync<JwtLoginResponse>(ct);
        mfaSession.Should().NotBeNull();
        mfaSession.AccessToken.Should().NotBeNull();

        await EnableEmailMfaAsync(harness, mfaSession.AccessToken, ct);

        var resendChallenge = await LoginAsync(harness.Client, "resend-user", "Secret123!", ct);
        resendChallenge.MfaChallengeToken.Should().NotBeNull();

        using var firstResend = await harness.Client.PostAsJsonAsync(
            "/auth/login/mfa/resend",
            new JwtMfaResendRequest { MfaChallengeToken = resendChallenge.MfaChallengeToken, Method = "Email" },
            ct);
        firstResend.StatusCode.Should().Be(HttpStatusCode.OK);

        using var secondResend = await harness.Client.PostAsJsonAsync(
            "/auth/login/mfa/resend",
            new JwtMfaResendRequest { MfaChallengeToken = resendChallenge.MfaChallengeToken, Method = "Email" },
            ct);
        secondResend.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await secondResend.Content.ReadAsStringAsync(ct)).Should().Contain("max_resends_exceeded");
    }

    [Fact]
    public async Task RegisterAsyncInitializesNonEmptyStringIdWhenInsertOwnIdAttributeIsAppliedAsync()
    {
        InsertOwnIdStringTestUser? captured = null;
        var storeMock = CreateInsertOwnIdStringMockStore(u => captured = u);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IUserStore<InsertOwnIdStringTestUser>>(storeMock.Object);
        services.AddIdentityCore<InsertOwnIdStringTestUser>().AddSignInManager();
        services.AddIdentityJwtApi<InsertOwnIdStringTestUser>(o =>
        {
            o.Issuer = "https://issuer.example.test";
            o.Audiences.Add("https://api.example.test");
            o.TokenHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            o.SigningKeys.Add(new EcdsaSigningKey
            {
                Kid = "ec-1",
                Algorithm = EcdsaSigningAlgorithm.ES256,
                Pem = ecdsa.ExportECPrivateKeyPem(),
                IsActiveSigningKey = true,
            });
        });

        await using var sp = services.BuildServiceProvider();
        await using var scope = sp.CreateAsyncScope();
        var authService = scope.ServiceProvider.GetRequiredService<IIdentityJwtAuthenticationService<InsertOwnIdStringTestUser>>();
        var result = await authService.RegisterAsync(
            new JwtRegisterRequest
            {
                UserName = "insert-own-string-id",
                Email = "insertownstring@example.test",
                Password = "Strong!Password123",
            },
            TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue();
        captured.Should().NotBeNull();
        captured.Id.Should().NotBeNullOrWhiteSpace();
        result.Value.Should().NotBeNull();
        result.Value.UserId.Should().Be(captured.Id);
    }

    private static async Task<JwtLoginResponse> LoginAsync(
        HttpClient client,
        string userName,
        string password,
        CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync(
            "/auth/login",
            new JwtLoginRequest { UserName = userName, Password = password },
            ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await response.Content.ReadFromJsonAsync<JwtLoginResponse>(ct);
        payload.Should().NotBeNull();
        return payload;
    }

    private static async Task<string> EnrollAuthenticatorAsync(
        JwtTestHostHarness harness,
        string accessToken,
        CancellationToken ct)
    {
        using var setupReq = new HttpRequestMessage(HttpMethod.Post, "/auth/mfa/authenticator/setup")
        {
            Content = JsonContent.Create(new JwtMfaAuthenticatorSetupRequest()),
        };
        setupReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var setupResp = await harness.Client.SendAsync(setupReq, ct);
        setupResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var setup = await setupResp.Content.ReadFromJsonAsync<JwtMfaAuthenticatorSetupResponse>(ct);
        setup.Should().NotBeNull();

        var totp = Rfc6238TestHelper.ComputeTotp(setup.SharedKey, harness.TimeProvider.GetUtcNow());
        using var confirmReq = new HttpRequestMessage(HttpMethod.Post, "/auth/mfa/authenticator/confirm")
        {
            Content = JsonContent.Create(new JwtMfaAuthenticatorConfirmRequest { Code = totp }),
        };
        confirmReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var confirmResp = await harness.Client.SendAsync(confirmReq, ct);
        confirmResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var confirm = await confirmResp.Content.ReadFromJsonAsync<JwtMfaAuthenticatorConfirmResponse>(ct);
        confirm.Should().NotBeNull();
        return confirm.RecoveryCodes[0];
    }

    private static async Task EnableEmailMfaAsync(
        JwtTestHostHarness harness,
        string accessToken,
        CancellationToken ct)
    {
        using var initReq = new HttpRequestMessage(HttpMethod.Post, "/auth/mfa/methods")
        {
            Content = JsonContent.Create(new JwtMfaMethodUpdateRequest { Method = "Email", Enabled = true }),
        };
        initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var initResp = await harness.Client.SendAsync(initReq, ct);
        initResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var init = await initResp.Content.ReadFromJsonAsync<JwtMfaMethodUpdateResponse>(ct);
        init.Should().NotBeNull();
        harness.CodeSender.LastSent.Should().NotBeNull();

        using var confirmReq = new HttpRequestMessage(HttpMethod.Post, "/auth/mfa/methods")
        {
            Content = JsonContent.Create(new JwtMfaMethodUpdateRequest
            {
                Method = "Email",
                Enabled = true,
                ChallengeToken = init.ChallengeToken,
                VerificationCode = harness.CodeSender.LastSent.Code,
            }),
        };
        confirmReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var confirmResp = await harness.Client.SendAsync(confirmReq, ct);
        confirmResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static Mock<IUserPasswordStore<InsertOwnIdStringTestUser>> CreateInsertOwnIdStringMockStore(
        Action<InsertOwnIdStringTestUser> onCreated)
    {
        var storeMock = new Mock<IUserPasswordStore<InsertOwnIdStringTestUser>>(MockBehavior.Strict);
        var emailStoreMock = storeMock.As<IUserEmailStore<InsertOwnIdStringTestUser>>();
        storeMock.Setup(s => s.Dispose());
        storeMock
            .Setup(s => s.SetUserNameAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<InsertOwnIdStringTestUser, string?, CancellationToken>((u, name, _) => u.UserName = name)
            .Returns(Task.CompletedTask);
        storeMock
            .Setup(s => s.GetUserNameAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((InsertOwnIdStringTestUser u, CancellationToken _) => u.UserName);
        storeMock
            .Setup(s => s.FindByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((InsertOwnIdStringTestUser?)null);
        storeMock
            .Setup(s => s.SetNormalizedUserNameAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<InsertOwnIdStringTestUser, string?, CancellationToken>((u, name, _) => u.NormalizedUserName = name)
            .Returns(Task.CompletedTask);
        storeMock
            .Setup(s => s.UpdateAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityResult.Success);
        storeMock
            .Setup(s => s.SetPasswordHashAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<InsertOwnIdStringTestUser, string?, CancellationToken>((u, hash, _) => u.PasswordHash = hash)
            .Returns(Task.CompletedTask);
        emailStoreMock
            .Setup(s => s.SetEmailAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<InsertOwnIdStringTestUser, string?, CancellationToken>((u, email, _) => u.Email = email)
            .Returns(Task.CompletedTask);
        emailStoreMock
            .Setup(s => s.GetEmailAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((InsertOwnIdStringTestUser u, CancellationToken _) => u.Email);
        emailStoreMock
            .Setup(s => s.SetEmailConfirmedAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback<InsertOwnIdStringTestUser, bool, CancellationToken>((u, confirmed, _) => u.EmailConfirmed = confirmed)
            .Returns(Task.CompletedTask);
        emailStoreMock
            .Setup(s => s.SetNormalizedEmailAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<InsertOwnIdStringTestUser, string?, CancellationToken>((u, email, _) => u.NormalizedEmail = email)
            .Returns(Task.CompletedTask);
        storeMock
            .Setup(s => s.CreateAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<CancellationToken>()))
            .Callback<InsertOwnIdStringTestUser, CancellationToken>((u, _) => onCreated?.Invoke(u))
            .ReturnsAsync(IdentityResult.Success);
        storeMock
            .Setup(s => s.GetUserIdAsync(It.IsAny<InsertOwnIdStringTestUser>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((InsertOwnIdStringTestUser u, CancellationToken _) => u.Id);
        return storeMock;
    }
}
