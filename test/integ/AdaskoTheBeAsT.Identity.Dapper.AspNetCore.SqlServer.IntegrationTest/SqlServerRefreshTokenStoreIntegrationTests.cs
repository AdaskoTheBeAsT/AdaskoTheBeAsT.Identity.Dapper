using System.Data;
using System.Globalization;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Refresh;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.IntegrationTest.Fixtures;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Options;
using AwesomeAssertions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.IntegrationTest;

[Collection(SqlServerJwtCollection.Name)]
public sealed class SqlServerRefreshTokenStoreIntegrationTests(SqlServerJwtFixture fixture)
{
    [Fact]
    public async Task ParallelRotateContentionProducesExactlyOneRotatedAndFifteenReplayedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        await using var scope = fixture.CreateStoreScope(new FakeTimeProvider(now));

        var initialHash = SqlHashHelper.Sha256Hex($"rt-race-{Guid.NewGuid():N}");
        var sessionId = $"sid-{Guid.NewGuid():N}";
        var userId = Guid.NewGuid().ToString("D");

        await scope.RefreshStore.StoreAsync(
            BuildRecord(initialHash, sessionId, userId, now),
            ct);

        var replacements = Enumerable.Range(0, 16)
            .Select(i => BuildRecord(SqlHashHelper.Sha256Hex(string.Create(CultureInfo.InvariantCulture, $"rt-next-{sessionId}-{i}")), sessionId, userId, now))
            .ToArray();

        using var barrier = new SemaphoreSlim(0, 16);
        var tasks = replacements.Select(async rep =>
        {
            await barrier.WaitAsync(ct);
            return await scope.RefreshStore.RotateAsync(initialHash, rep, now.AddMinutes(1), ct);
        }).ToArray();

        barrier.Release(16);
        var results = await Task.WhenAll(tasks);

        results.Count(r => r.Status == RefreshTokenRotationStatus.Rotated).Should().Be(1);
        results.Count(r => r.Status == RefreshTokenRotationStatus.Replayed).Should().Be(15);

        var winner = results.Single(r => r.Status == RefreshTokenRotationStatus.Rotated);
        var consumedOriginal = await scope.RefreshStore.FindByHashAsync(initialHash, ct);
        consumedOriginal.Should().NotBeNull();
        consumedOriginal.ConsumedAtUtc.Should().Be(now.AddMinutes(1));
        consumedOriginal.ReplacedByTokenHash.Should().NotBeNullOrWhiteSpace();

        var activeReplacement = await scope.RefreshStore.FindByHashAsync(consumedOriginal.ReplacedByTokenHash, ct);
        activeReplacement.Should().NotBeNull();
        activeReplacement.ConsumedAtUtc.Should().BeNull();
        _ = winner;
    }

    [Fact]
    public async Task RotateHandlesRevokedExpiredAndSessionUserScopedRevocationAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 11, 10, 13, 0, 0, TimeSpan.Zero);
        await using var scope = fixture.CreateStoreScope(new FakeTimeProvider(now));

        var userId = Guid.NewGuid().ToString("D");
        var sessionA = $"sid-a-{Guid.NewGuid():N}";
        var sessionB = $"sid-b-{Guid.NewGuid():N}";
        var hashA = SqlHashHelper.Sha256Hex($"hash-a-{Guid.NewGuid():N}");
        var hashB = SqlHashHelper.Sha256Hex($"hash-b-{Guid.NewGuid():N}");

        await scope.RefreshStore.StoreAsync(BuildRecord(hashA, sessionA, userId, now), ct);
        await scope.RefreshStore.StoreAsync(BuildRecord(hashB, sessionB, userId, now), ct);

        (await scope.RefreshStore.RevokeSessionAsync(sessionA, now, "logout", ct)).Should().Be(1);

        var rotateRevoked = await scope.RefreshStore.RotateAsync(
            hashA,
            BuildRecord(SqlHashHelper.Sha256Hex($"rep-{Guid.NewGuid():N}"), sessionA, userId, now),
            now,
            ct);
        rotateRevoked.Status.Should().Be(RefreshTokenRotationStatus.Revoked);

        var unknownRotate = await scope.RefreshStore.RotateAsync(
            SqlHashHelper.Sha256Hex($"missing-{Guid.NewGuid():N}"),
            BuildRecord(SqlHashHelper.Sha256Hex($"rep2-{Guid.NewGuid():N}"), sessionB, userId, now),
            now,
            ct);
        unknownRotate.Status.Should().Be(RefreshTokenRotationStatus.NotFoundOrExpired);

        (await scope.RefreshStore.RevokeAllUserSessionsAsync(userId, now, "compromised", ct)).Should().Equal(sessionB);
        var foundB = await scope.RefreshStore.FindByHashAsync(hashB, ct);
        foundB.Should().NotBeNull();
        foundB.RevokedAtUtc.Should().Be(now);
    }

    [Fact]
    public async Task CustomSchemaAndOptionsValidatorEnforceSafeSqlIdentifiersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;
        await using var customScope = fixture.CreateStoreScope(new FakeTimeProvider(now), SqlServerJwtFixture.CustomSchemaName);

        var hash = SqlHashHelper.Sha256Hex($"custom-schema-{Guid.NewGuid():N}");
        await customScope.RefreshStore.StoreAsync(BuildRecord(hash, "sid-custom", "u-custom", now), ct);
        (await customScope.RefreshStore.FindByHashAsync(hash, ct)).Should().NotBeNull();

        var validator = new IdentityJwtSqlServerOptionsValidator();
        var injectionAttempt = new IdentityJwtSqlServerOptions
        {
            ConnectionString = fixture.ConnectionString,
            SchemaName = "dbo]; DROP TABLE Users; --",
        };
        validator.Validate(name: null, injectionAttempt).Failed.Should().BeTrue();

        var factoryConfigured = new IdentityJwtSqlServerOptions
        {
            ConnectionFactory = _ => new SqlConnection(fixture.ConnectionString),
            SchemaName = SqlServerJwtFixture.CustomSchemaName,
        };
        validator.Validate(name: null, factoryConfigured).Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task RotateRetriesSqlDeadlockWithoutBlockingOnFakeTimeProviderAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 11, 10, 13, 30, 0, TimeSpan.Zero);
        await using var scope = fixture.CreateStoreScope(new FakeTimeProvider(now));

        var sessionId = $"sid-deadlock-{Guid.NewGuid():N}";
        var userId = Guid.NewGuid().ToString("D");

        // Keep consumedHash < activeHash in clustered index order so RotateAsync acquires consumedHash
        // before blocking on activeHash during session revocation, forming a deterministic deadlock cycle.
        var consumedHash = $"00-{SqlHashHelper.Sha256Hex($"rt-dl-a-{sessionId}")}";
        var activeHash = $"zz-{SqlHashHelper.Sha256Hex($"rt-dl-b-{sessionId}")}";

        await scope.RefreshStore.StoreAsync(
            BuildRecord(consumedHash, sessionId, userId, now) with { ConsumedAtUtc = now, ReplacedByTokenHash = activeHash },
            ct);
        await scope.RefreshStore.StoreAsync(
            BuildRecord(activeHash, sessionId, userId, now),
            ct);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));
        var boundedCt = timeoutCts.Token;

        await using var blockerConnection = new SqlConnection(fixture.ConnectionString);
        await blockerConnection.OpenAsync(boundedCt);
        await blockerConnection.ExecuteAsync(new CommandDefinition("SET DEADLOCK_PRIORITY HIGH;", cancellationToken: boundedCt));

        await using var blockerTransaction = await blockerConnection.BeginTransactionAsync(IsolationLevel.ReadCommitted, boundedCt);
        var blockerSpid = await blockerConnection.ExecuteScalarAsync<int>(
            new CommandDefinition("SELECT @@SPID;", transaction: blockerTransaction, cancellationToken: boundedCt));

        await blockerConnection.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT TOP (1) 1 FROM [dbo].[IdentityJwtRefreshTokens] WITH (XLOCK, ROWLOCK, HOLDLOCK) WHERE [TokenHash] = @TokenHash;",
                new { TokenHash = new DbString { Value = activeHash, IsAnsi = true, Length = 128 } },
                transaction: blockerTransaction,
                cancellationToken: boundedCt));

        var replacement = BuildRecord(SqlHashHelper.Sha256Hex($"rt-dl-rep-{sessionId}"), sessionId, userId, now);
        var rotateTask = scope.RefreshStore.RotateAsync(consumedHash, replacement, now.AddMinutes(1), boundedCt);

        await WaitForBlockedSessionAsync(fixture.ConnectionString, blockerSpid, boundedCt);

        await blockerConnection.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT TOP (1) 1 FROM [dbo].[IdentityJwtRefreshTokens] WITH (XLOCK, ROWLOCK, HOLDLOCK) WHERE [TokenHash] = @TokenHash;",
                new { TokenHash = new DbString { Value = consumedHash, IsAnsi = true, Length = 128 } },
                transaction: blockerTransaction,
                cancellationToken: boundedCt));

        await blockerTransaction.RollbackAsync(boundedCt);

        var result = await rotateTask;
        result.Status.Should().Be(RefreshTokenRotationStatus.Replayed);

        var revokedActive = await scope.RefreshStore.FindByHashAsync(activeHash, ct);
        revokedActive.Should().NotBeNull();
        revokedActive.RevokedAtUtc.Should().Be(now.AddMinutes(1));
    }

    private static async Task WaitForBlockedSessionAsync(
        string connectionString,
        int blockerSpid,
        CancellationToken ct)
    {
        await using var observerConnection = new SqlConnection(connectionString);
        await observerConnection.OpenAsync(ct);

        while (!ct.IsCancellationRequested)
        {
            var blockedCount = await observerConnection.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @BlockerSpid;",
                    new { BlockerSpid = blockerSpid },
                    cancellationToken: ct));

            if (blockedCount > 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), ct);
        }

        ct.ThrowIfCancellationRequested();
    }

    private static RefreshTokenRecord BuildRecord(
        string hash,
        string sessionId,
        string userId,
        DateTimeOffset now) =>
        new(
            Guid.NewGuid(),
            hash,
            "v1",
            sessionId,
            userId,
            "stamp-1",
            "pwd,mfa,otp",
            now,
            now.AddDays(7),
            now.AddDays(30));
}
