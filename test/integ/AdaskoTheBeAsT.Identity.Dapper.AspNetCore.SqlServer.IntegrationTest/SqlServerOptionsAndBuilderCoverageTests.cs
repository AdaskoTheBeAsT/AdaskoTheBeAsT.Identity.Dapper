using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Hosting;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.IntegrationTest.Fixtures;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Internal;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Stores;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.IntegrationTest;

public sealed class SqlServerOptionsAndBuilderCoverageTests
{
    [Fact]
    public async Task ValidationBuilderRegistersSqlServerOpaqueAndClaimCatalogStoresAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityJwtValidation(o =>
            {
                o.Issuer = "https://auth.example.test";
                o.Audiences.Add("https://api.example.test");
                o.AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly;
                o.TokenHashKey = new string('s', 32);
            })
            .AddSqlServerOpaqueAccessTokenStore(o =>
                o.ConnectionString = "Server=localhost;Database=Unused;Integrated Security=True")
            .AddSqlServerClaimCatalogStore(o =>
                o.ConnectionString = "Server=localhost;Database=Unused;Integrated Security=True");

        await using var sp = services.BuildServiceProvider();
        sp.GetRequiredService<IOpaqueAccessTokenStore>().Should().BeOfType<SqlServerOpaqueAccessTokenStore>();
        sp.GetRequiredService<IJwtClaimCatalogStore>().Should().BeOfType<SqlServerJwtClaimCatalogStore>();
    }

    [Fact]
    public void OptionsValidatorRejectsMissingConnectionAndNonPositiveCleanupSettings()
    {
        var validator = new IdentityJwtSqlServerOptionsValidator();
        var invalid = new IdentityJwtSqlServerOptions
        {
            ConnectionString = null,
            ConnectionFactory = null,
            CleanupInterval = TimeSpan.Zero,
            CleanupBatchSize = 0,
        };

        var result = validator.Validate(name: null, invalid);
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("ConnectionString or ConnectionFactory", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("CleanupInterval", StringComparison.Ordinal));
        result.Failures.Should().Contain(f => f.Contains("CleanupBatchSize", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CleanupHostedServiceLogsWarningWhenPruneThrowsDuringBackgroundTickAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using var logger = new CapturingCleanupLogger<JwtStoreCleanupHostedService>();

        var failingOpaqueStore = new Mock<IOpaqueAccessTokenStore>(MockBehavior.Strict);
        failingOpaqueStore
            .Setup(s => s.PruneExpiredAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated prune failure."));

        var services = new ServiceCollection();
        services.AddSingleton(failingOpaqueStore.Object);
        await using var sp = services.BuildServiceProvider();

        var optionsMonitorMock = new Mock<IOptionsMonitor<IdentityJwtSqlServerOptions>>(MockBehavior.Strict);
        optionsMonitorMock.Setup(m => m.CurrentValue).Returns(new IdentityJwtSqlServerOptions
        {
            ConnectionString = "Server=localhost;Database=Unused;Integrated Security=True",
            EnableCleanupHostedService = true,
            CleanupInterval = TimeSpan.FromSeconds(5),
            CleanupBatchSize = 10,
        });

        using var hostedService = new JwtStoreCleanupHostedService(
            sp,
            optionsMonitorMock.Object,
            clock,
            logger);

        await hostedService.StartAsync(ct);

        var signaled = false;
        for (var i = 0; i < 40 && !signaled; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(5));
            signaled = await logger.WaitForWarningAsync(TimeSpan.FromMilliseconds(50), ct);
        }

        await hostedService.StopAsync(ct);

        signaled.Should().BeTrue();
        logger.LastWarningException.Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Be("Simulated prune failure.");
    }

    [Fact]
    public async Task CleanupHostedServiceReturnsEarlyWhenDisabledOrBatchSizeNonPositiveAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using var logger = new CapturingCleanupLogger<JwtStoreCleanupHostedService>();

        var services = new ServiceCollection();
        await using var sp = services.BuildServiceProvider();

        var optionsMonitorMock = new Mock<IOptionsMonitor<IdentityJwtSqlServerOptions>>(MockBehavior.Strict);
        optionsMonitorMock.Setup(m => m.CurrentValue).Returns(new IdentityJwtSqlServerOptions
        {
            ConnectionString = "Server=localhost;Database=Unused;Integrated Security=True",
            EnableCleanupHostedService = false,
            CleanupBatchSize = 0,
        });

        using var hostedService = new JwtStoreCleanupHostedService(
            sp,
            optionsMonitorMock.Object,
            clock,
            logger);

        await hostedService.RunCleanupCycleAsync(ct);
        await hostedService.StartAsync(ct);
        await hostedService.StopAsync(ct);
        logger.WarningCount.Should().Be(0);
    }

    [Fact]
    public async Task SqlServerStoresReturnEarlyOnInvalidBatchSizeOrBlankIdentifiersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow();
        var connectionFactory = new Mock<ISqlServerJwtConnectionFactory>(MockBehavior.Strict);
        var optionsMonitor = new Mock<IOptionsMonitor<IdentityJwtSqlServerOptions>>(MockBehavior.Strict);
        optionsMonitor.Setup(m => m.CurrentValue).Returns(new IdentityJwtSqlServerOptions
        {
            ConnectionString = "Server=localhost;Database=Unused;Integrated Security=True",
        });

        var opaqueStore = new SqlServerOpaqueAccessTokenStore(connectionFactory.Object, optionsMonitor.Object, clock);
        var refreshStore = new SqlServerRefreshTokenStore(connectionFactory.Object, optionsMonitor.Object, clock);
        var revocationStore = new SqlServerTokenRevocationStore(connectionFactory.Object, optionsMonitor.Object, clock);
        var mfaStore = new SqlServerMfaChallengeStore(connectionFactory.Object, optionsMonitor.Object, clock);

        (await opaqueStore.FindByHashAsync(" ", ct)).Should().BeNull();
        (await opaqueStore.RevokeByJwtIdAsync(" ", now, "logout", ct)).Should().BeFalse();
        (await opaqueStore.RevokeSessionAsync(" ", now, "logout", ct)).Should().Be(0);
        (await opaqueStore.RevokeAllUserTokensAsync(" ", now, "logout", ct)).Should().Be(0);
        (await opaqueStore.PruneExpiredAsync(0, ct)).Should().Be(0);
        (await refreshStore.RevokeSessionAsync(" ", now, "logout", ct)).Should().Be(0);
        (await refreshStore.PruneExpiredAsync(0, ct)).Should().Be(0);
        (await revocationStore.PruneExpiredAsync(0, ct)).Should().Be(0);
        (await mfaStore.PruneExpiredAsync(0, ct)).Should().Be(0);
    }
}
