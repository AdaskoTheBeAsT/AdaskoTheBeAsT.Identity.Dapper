using System.Globalization;
using System.Security.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Mfa;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Refresh;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Revocation;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;
using AwesomeAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using MSOptions = Microsoft.Extensions.Options.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

public sealed class StoreImplementationTests
{
    [Fact]
    public async Task ClaimCatalogUpdatesExistingDefinitionsAndHonorsInactiveKindsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryJwtClaimCatalogStore();
        var kind = await store.UpsertClaimKindAsync(new ClaimKindUpsertRequest("Workspace", IncludeInAccessToken: true), ct);
        var definition = await store.UpsertClaimDefinitionAsync(new ClaimDefinitionUpsertRequest(kind.Name, "workspace_id"), ct);
        var claims = new List<Claim> { new("WORKSPACE_ID", "7"), new("workspace_id", "7"), new("unknown", "ignored") };
        store.SetUserClaims("user-1", claims);
        claims.Clear();

        var resolved = await store.GetUserClaimsForTransformationAsync("user-1", allowedKindNames: null, ct);
        resolved.Should().ContainSingle().Which.ClaimValue.Should().Be("7");

        var updated = await store.UpsertClaimDefinitionAsync(
            new ClaimDefinitionUpsertRequest("workspace", "WORKSPACE_ID", ClaimValueTypes.Integer, IsActive: false),
            ct);
        updated.Id.Should().Be(definition.Id);
        updated.ValueType.Should().Be(ClaimValueTypes.Integer);
        (await store.GetClaimDefinitionsAsync("WORKSPACE", includeInactive: false, ct)).Should().BeEmpty();
        (await store.GetClaimDefinitionsAsync("WORKSPACE", includeInactive: true, ct)).Should().ContainSingle().Which.Should().Be(updated);
        (await store.GetUserClaimsForTransformationAsync("user-1", allowedKindNames: null, ct)).Should().BeEmpty();

        await store.UpsertClaimDefinitionAsync(new ClaimDefinitionUpsertRequest(kind.Name, "workspace_id"), ct);
        var inactiveKind = await store.UpsertClaimKindAsync(new ClaimKindUpsertRequest("workspace", IsActive: false), ct);
        inactiveKind.Id.Should().Be(kind.Id);
        (await store.GetClaimKindsAsync(includeInactive: false, ct)).Should().NotContain(k => k.Id == kind.Id);
        (await store.GetClaimDefinitionsAsync("workspace", includeInactive: false, ct)).Should().BeEmpty();

        await store.UpsertClaimKindAsync(new ClaimKindUpsertRequest(kind.Name), ct);
        store.RemoveUserClaims("user-1");
        (await store.GetUserClaimsForTransformationAsync("user-1", allowedKindNames: null, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task InMemoryRefreshStoreRotatesAtomicallyUnderSixteenWayParallelRaceAsync()
    {
        var time = new AdjustableTimeProvider();
        var store = new InMemoryRefreshTokenStore(time, MSOptions.Create(new IdentityJwtOptions()));
        var ct = TestContext.Current.CancellationToken;
        var now = time.GetUtcNow();

        var parent = CreateRefreshRecord("hash-parent", "sid-race", "uid-1", now);
        await store.StoreAsync(parent, ct);

        using var barrier = new Barrier(16);
        var tasks = Enumerable.Range(0, 16)
            .Select(async i => await Task.Run(
                async () =>
                {
                    barrier.SignalAndWait(ct);
                    var replacement = CreateRefreshRecord(string.Create(CultureInfo.InvariantCulture, $"hash-child-{i}"), "sid-race", "uid-1", now);
                    return await store.RotateAsync("hash-parent", replacement, now, ct);
                },
                ct))
            .ToArray();

        var results = await Task.WhenAll(tasks);
        var winner = results.Should().ContainSingle(r => r.Status == RefreshTokenRotationStatus.Rotated).Which;
        results.Count(r => r.Status == RefreshTokenRotationStatus.Replayed).Should().Be(15);
        var replacement = await store.FindByHashAsync(winner.ReplacementRecord!.TokenHash, ct);
        replacement!.RevokedAtUtc.Should().Be(now);
        replacement.RevocationReason.Should().Be("refresh_token_replay");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshStoreRejectsRotationAtEitherExpiryBoundaryAsync(bool sessionExpiresFirst)
    {
        var time = new AdjustableTimeProvider();
        var store = new InMemoryRefreshTokenStore(time);
        var ct = TestContext.Current.CancellationToken;
        var now = time.GetUtcNow();
        var expiry = now.AddMinutes(1);
        var issued = CreateRefreshRecord("parent", "session", "user", now);
        issued = sessionExpiresFirst ? issued with { SessionExpiresAtUtc = expiry } : issued with { ExpiresAtUtc = expiry };
        var child = CreateRefreshRecord("child", issued.SessionId, issued.UserId, expiry);
        await store.StoreAsync(issued, ct);

        (await store.RotateAsync(" ", child, expiry, ct)).ExistingRecord.Should().BeNull();
        (await store.RotateAsync(issued.TokenHash, child, expiry, ct)).Status.Should().Be(RefreshTokenRotationStatus.NotFoundOrExpired);
        (await store.FindByHashAsync(child.TokenHash, ct)).Should().BeNull();
        (await store.FindByHashAsync(issued.TokenHash, ct)).Should().Be(issued);

        time.Advance(TimeSpan.FromMinutes(1));
        (await store.PruneExpiredAsync(0, ct)).Should().Be(0);
        (await store.PruneExpiredAsync(1, ct)).Should().Be(1);
        (await store.FindByHashAsync(issued.TokenHash, ct)).Should().BeNull();
    }

    [Fact]
    public async Task InMemoryRefreshStoreEvictsOldestEntriesAndSupportsSessionRevocationAndPruningAsync()
    {
        var time = new AdjustableTimeProvider();
        var store = new InMemoryRefreshTokenStore(
            time,
            MSOptions.Create(new IdentityJwtOptions { InMemoryRefreshTokenCapacity = 2 }));
        var ct = TestContext.Current.CancellationToken;
        var now = time.GetUtcNow();

        await store.StoreAsync(CreateRefreshRecord("h-1", "s-1", "u-1", now), ct);
        await store.StoreAsync(CreateRefreshRecord("h-2", "s-2", "u-1", now), ct);
        await store.StoreAsync(CreateRefreshRecord("h-3", "s-3", "u-1", now), ct);

        (await store.FindByHashAsync("h-1", ct)).Should().BeNull();
        (await store.FindByHashAsync("h-2", ct)).Should().NotBeNull();
        (await store.FindByHashAsync("h-3", ct)).Should().NotBeNull();

        await store.RevokeSessionAsync("s-2", now, "logout", ct);
        var rotatedRevoked = await store.RotateAsync("h-2", CreateRefreshRecord("h-2b", "s-2", "u-1", now), now, ct);
        rotatedRevoked.Status.Should().Be(RefreshTokenRotationStatus.Revoked);

        var revokedSessions = await store.RevokeAllUserSessionsAsync("u-1", now, "compromise", ct);
        revokedSessions.Should().Contain("s-3");

        time.Advance(TimeSpan.FromDays(40));
        var pruned = await store.PruneExpiredAsync(10, ct);
        pruned.Should().BePositive();
    }

    [Fact]
    public async Task InMemoryMfaStoreReplacesRecordsEvictsOldestAndPrunesInBatchesAsync()
    {
        var time = new AdjustableTimeProvider();
        var options = new IdentityJwtOptions();
        options.Mfa.InMemoryChallengeCapacity = 2;
        var store = new InMemoryMfaChallengeStore(time, MSOptions.Create(options));
        var ct = TestContext.Current.CancellationToken;
        var now = time.GetUtcNow();
        var original = CreateEmailChallenge(now);
        var replacement = original with { AttemptCount = 1 };
        var second = original with { TokenHash = "second", ExpiresAtUtc = now.AddMinutes(2) };
        var third = original with { TokenHash = "third", ExpiresAtUtc = now.AddMinutes(3) };

        await store.StoreAsync(original, ct);
        await store.StoreAsync(second, ct);
        await store.StoreAsync(replacement, ct);
        (await store.FindAsync(original.TokenHash, now, ct)).Should().Be(replacement);
        await store.StoreAsync(third, ct);
        (await store.FindAsync(original.TokenHash, now, ct)).Should().BeNull();

        time.Advance(TimeSpan.FromMinutes(3));
        (await store.PruneExpiredAsync(batchSize: 0, ct)).Should().Be(0);
        (await store.PruneExpiredAsync(batchSize: 1, ct)).Should().Be(1);
        (await store.PruneExpiredAsync(batchSize: 1, ct)).Should().Be(1);
        (await store.PruneExpiredAsync(batchSize: 1, ct)).Should().Be(0);
    }

    [Fact]
    public async Task InMemoryMfaStoreRejectsStaleResendsAndExpiredChallengesAsync()
    {
        var time = new AdjustableTimeProvider();
        var store = new InMemoryMfaChallengeStore(time);
        var ct = TestContext.Current.CancellationToken;
        var now = time.GetUtcNow();
        var challenge = CreateEmailChallenge(now);
        var hash = challenge.TokenHash;
        var cooldown = challenge.ResendAvailableAtUtc!.Value;
        var nextCooldown = cooldown.AddSeconds(30);
        await store.StoreAsync(challenge, ct);

        (await store.UpdateOtpStateAsync(hash, "Email", "new", "v1", 0, nextCooldown, cooldown, ct)).Should().BeFalse();
        (await store.UpdateOtpStateAsync(hash, "Email", "new", "v1", 1, nextCooldown, now, ct)).Should().BeFalse();
        (await store.UpdateOtpStateAsync(hash, "Email", "new", "v1", 2, nextCooldown, cooldown, ct)).Should().BeFalse();
        (await store.FindAsync(hash, cooldown, ct)).Should().Be(challenge);
        (await store.UpdateOtpStateAsync(hash, "Email", "new", "v1", 1, nextCooldown, cooldown, ct)).Should().BeTrue();
        (await store.UpdateOtpStateAsync(hash, "Email", "stale", "v1", 1, nextCooldown, nextCooldown, ct)).Should().BeFalse();
        (await store.FindAsync(hash, nextCooldown, ct))!.OtpCodeHash.Should().Be("new");

        var expiry = challenge.ExpiresAtUtc;
        await store.StoreAsync(challenge with { TokenHash = "expired-find" }, ct);
        await store.StoreAsync(challenge with { TokenHash = "expired-consume" }, ct);
        (await store.UpdateOtpStateAsync(hash, "Email", "late", "v1", 2, nextCooldown, expiry, ct)).Should().BeFalse();
        (await store.IncrementAttemptAsync(hash, expiry, ct)).Status.Should().Be(MfaChallengeAttemptStatus.NotFoundOrExpired);
        (await store.FindAsync("expired-find", expiry, ct)).Should().BeNull();
        (await store.ConsumeAsync("expired-consume", expiry, ct)).Should().BeFalse();
        (await store.FindAsync("expired-consume", now, ct)).Should().BeNull();

        (await store.TryRecordUsedOtpAsync("guard", "v1", challenge.UserId, now, expiry, ct)).Should().BeTrue();
        (await store.TryRecordUsedOtpAsync("guard", "v1", challenge.UserId, expiry, expiry.AddMinutes(1), ct)).Should().BeTrue();
        (await store.TryRecordUsedOtpAsync("guard", "v1", challenge.UserId, expiry, expiry.AddMinutes(1), ct)).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MfaChallengeStoresEnforceMaxAttemptsResendReplayAndSingleConsumeAsync(bool distributed)
    {
        var time = new AdjustableTimeProvider();
        IMfaChallengeStore store = distributed
            ? new DistributedCacheMfaChallengeStore(new TestAtomicMfaChallengeCache())
            : new InMemoryMfaChallengeStore(time, MSOptions.Create(new IdentityJwtOptions()));
        var ct = TestContext.Current.CancellationToken;
        var now = time.GetUtcNow();

        var record = new MfaChallengeRecord(
            Guid.NewGuid(),
            "ch-hash-1",
            "hk-1",
            MfaChallengePurpose.LoginChallenge,
            "user-1",
            "stamp-1",
            "Authenticator,Email",
            "Email",
            "otp-hash-initial",
            AttemptCount: 0,
            MaxAttempts: 5,
            ResendCount: 0,
            ResendAvailableAtUtc: now.AddSeconds(30),
            CreatedAtUtc: now,
            ExpiresAtUtc: now.AddMinutes(5));

        await store.StoreAsync(record, ct);
        var updatedOk = await store.UpdateOtpStateAsync(
            "ch-hash-1",
            "Email",
            "otp-hash-resent",
            "hk-1",
            resendCount: 1,
            resendAvailableAtUtc: now.AddSeconds(60),
            nowUtc: now.AddSeconds(31),
            ct);
        updatedOk.Should().BeTrue();
        var updated = await store.FindAsync("ch-hash-1", now.AddSeconds(31), ct);
        updated!.OtpCodeHash.Should().Be("otp-hash-resent");
        updated.ResendCount.Should().Be(1);

        (await store.TryRecordUsedOtpAsync("replay-hash-1", "hk-1", "user-1", now, now.AddMinutes(5), ct)).Should().BeTrue();
        (await store.TryRecordUsedOtpAsync("replay-hash-1", "hk-1", "user-1", now, now.AddMinutes(5), ct)).Should().BeFalse();

        for (var i = 1; i <= 5; i++)
        {
            var attempt = await store.IncrementAttemptAsync("ch-hash-1", now, ct);
            attempt.Status.Should().Be(MfaChallengeAttemptStatus.Allowed);
        }

        var sixthAttempt = await store.IncrementAttemptAsync("ch-hash-1", now, ct);
        sixthAttempt.Status.Should().Be(MfaChallengeAttemptStatus.Exhausted);
    }

    [Fact]
    public async Task DistributedMfaStoresShareAtomicAttemptResendConsumptionAndReplayStateAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await JwtTestHostHarness.CreateAsync(configureBuilder: builder =>
        {
            builder.Services.AddDistributedMemoryCache();
            builder.AddDistributedCacheStores<TestUser, TestAtomicMfaChallengeCache>();
        });
        var now = harness.TimeProvider.GetUtcNow();
        var provider = harness.Services;
        var first = provider.GetRequiredService<IMfaChallengeStore>();
        var second = new DistributedCacheMfaChallengeStore(provider.GetRequiredService<IAtomicMfaChallengeCache>());
        provider.GetRequiredService<ITokenRevocationStore>().Should().BeOfType<DistributedCacheTokenRevocationStore>();
        provider.GetRequiredService<IRefreshTokenStore>().Should().BeOfType<InMemoryRefreshTokenStore>();

        var record = CreateEmailChallenge(now);
        await first.StoreAsync(record, ct);
        (await second.UpdateOtpStateAsync(record.TokenHash, "Email", "early", "v1", 1, now.AddMinutes(2), now, ct))
            .Should().BeFalse();

        var nowAfterCooldown = now.AddSeconds(30);
        var resends = await RunConcurrentOperationsAsync(
            first,
            second,
            (store, i) => store.UpdateOtpStateAsync(
                record.TokenHash, "Email", string.Create(CultureInfo.InvariantCulture, $"otp-{i}"), "v1", 1, now.AddMinutes(2), nowAfterCooldown, ct),
            ct);
        resends.Count(won => won).Should().Be(1);
        var winner = Array.IndexOf(resends, value: true);
        var current = await first.FindAsync(record.TokenHash, nowAfterCooldown, ct);
        current!.OtpCodeHash.Should().Be(string.Create(CultureInfo.InvariantCulture, $"otp-{winner}"));
        current.ResendCount.Should().Be(1);

        var attempts = await RunConcurrentOperationsAsync(
            first, second, (store, _) => store.IncrementAttemptAsync(record.TokenHash, nowAfterCooldown, ct), ct);
        attempts.Where(a => a.Status == MfaChallengeAttemptStatus.Allowed)
            .Select(a => a.Record!.AttemptCount).Order().Should().Equal(1, 2, 3, 4, 5);
        attempts.Count(a => a.Status == MfaChallengeAttemptStatus.Exhausted).Should().Be(1);
        attempts.Count(a => a.Status == MfaChallengeAttemptStatus.NotFoundOrExpired).Should().Be(10);

        var another = record with { TokenHash = "second-challenge", ChallengeId = Guid.NewGuid() };
        await first.StoreAsync(another, ct);
        var consumed = await RunConcurrentOperationsAsync(
            first, second, (store, _) => store.ConsumeAsync(another.TokenHash, now, ct), ct);
        consumed.Count(won => won).Should().Be(1);

        var replay = await RunConcurrentOperationsAsync(
            first, second, (store, _) => store.TryRecordUsedOtpAsync("guard", "v1", "user-1", now, now.AddSeconds(90), ct), ct);
        replay.Count(won => won).Should().Be(1);
        (await second.TryRecordUsedOtpAsync("guard", "v1", "user-1", now.AddSeconds(90), now.AddMinutes(3), ct))
            .Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevocationStoresSupportJtiSessionAndUserCutoffSemanticsAsync(bool distributed)
    {
        var time = new AdjustableTimeProvider();
        var cache = new MemoryDistributedCache(MSOptions.Create(new MemoryDistributedCacheOptions()));
        ITokenRevocationStore store = distributed
            ? new DistributedCacheTokenRevocationStore(cache, time)
            : new InMemoryTokenRevocationStore(time, MSOptions.Create(new IdentityJwtOptions()));
        var ct = TestContext.Current.CancellationToken;
        var now = time.GetUtcNow();
        const string issuer = "https://auth.example.test";

        await store.RevokeAsync(
            new TokenRevocationEntry(issuer, RevocationSubjectType.Jti, "jti-1", now, now.AddMinutes(10), RevokedBeforeUtc: null, "logout"),
            ct);
        await store.RevokeAsync(
            new TokenRevocationEntry(issuer, RevocationSubjectType.SessionId, "sid-1", now, now.AddMinutes(10), RevokedBeforeUtc: null, "logout"),
            ct);
        await store.RevokeAsync(
            new TokenRevocationEntry(issuer, RevocationSubjectType.UserId, "uid-1", now, now.AddMinutes(10), now, "revoke-all"),
            ct);

        (await store.IsRevokedAsync(new TokenRevocationCheckContext(issuer, "jti-1", "other", "other", now.AddSeconds(5)), ct))
            .Should().BeTrue();
        (await store.IsRevokedAsync(new TokenRevocationCheckContext(issuer, "other", "sid-1", "other", now.AddSeconds(5)), ct))
            .Should().BeTrue();
        (await store.IsRevokedAsync(new TokenRevocationCheckContext(issuer, "other", "other", "uid-1", now), ct))
            .Should().BeTrue();
        (await store.IsRevokedAsync(new TokenRevocationCheckContext(issuer, "other", "other", "uid-1", now.AddSeconds(1)), ct))
            .Should().BeFalse();
    }

    [Fact]
    public async Task InMemoryRevocationStoreNeverShortensCutoffOrExpiryAsync()
    {
        var time = new AdjustableTimeProvider();
        var store = new InMemoryTokenRevocationStore(time);
        var ct = TestContext.Current.CancellationToken;
        var now = time.GetUtcNow();
        var cutoff = now.AddSeconds(10);
        var user = new TokenRevocationEntry("issuer", RevocationSubjectType.UserId, "user", now, now.AddMinutes(2), cutoff, "logout");
        var check = new TokenRevocationCheckContext(user.Issuer, JwtId: null, SessionId: null, user.SubjectKey, cutoff);

        await store.RevokeAsync(user, ct);
        await store.RevokeAsync(user with { ExpiresAtUtc = now.AddMinutes(1), RevokedBeforeUtc = now }, ct);
        await store.RevokeAsync(user with { ExpiresAtUtc = now.AddMinutes(3), RevokedBeforeUtc = null }, ct);
        (await store.IsRevokedAsync(check with { IssuedAtUtc = cutoff.AddTicks(1) }, ct)).Should().BeFalse();
        (await store.IsRevokedAsync(check with { Issuer = "other" }, ct)).Should().BeFalse();
        (await store.IsRevokedAsync(check with { IssuedAtUtc = null }, ct)).Should().BeTrue();

        time.Advance(TimeSpan.FromMinutes(2));
        (await store.IsRevokedAsync(check, ct)).Should().BeTrue();
        time.Advance(TimeSpan.FromMinutes(1));
        (await store.IsRevokedAsync(check, ct)).Should().BeFalse();
        (await store.PruneExpiredAsync(1, ct)).Should().Be(0);
    }

    [Fact]
    public async Task InMemoryRevocationStoreEvictsOldestAndPrunesExpiredEntriesInBatchesAsync()
    {
        var time = new AdjustableTimeProvider();
        var store = new InMemoryTokenRevocationStore(time, MSOptions.Create(new IdentityJwtOptions { InMemoryRevocationCapacity = 2 }));
        var ct = TestContext.Current.CancellationToken;
        var now = time.GetUtcNow();
        var first = new TokenRevocationEntry("issuer", RevocationSubjectType.Jti, "first", now, now.AddMinutes(1), RevokedBeforeUtc: null, "logout");
        var check = new TokenRevocationCheckContext(first.Issuer, first.SubjectKey, SessionId: null, UserId: null, now);

        await store.RevokeAsync(first, ct);
        await store.RevokeAsync(first with { SubjectKey = "second" }, ct);
        await store.RevokeAsync(first with { SubjectKey = "already-expired", ExpiresAtUtc = now }, ct);
        (await store.IsRevokedAsync(check, ct)).Should().BeTrue();
        await store.RevokeAsync(first with { SubjectKey = "third" }, ct);
        (await store.IsRevokedAsync(check, ct)).Should().BeFalse();
        (await store.IsRevokedAsync(check with { JwtId = "second" }, ct)).Should().BeTrue();
        (await store.IsRevokedAsync(check with { JwtId = "third" }, ct)).Should().BeTrue();

        time.Advance(TimeSpan.FromMinutes(1));
        (await store.PruneExpiredAsync(0, ct)).Should().Be(0);
        (await store.PruneExpiredAsync(1, ct)).Should().Be(1);
        (await store.PruneExpiredAsync(1, ct)).Should().Be(1);
        (await store.PruneExpiredAsync(1, ct)).Should().Be(0);
    }

    private static MfaChallengeRecord CreateEmailChallenge(DateTimeOffset now) =>
        new(
            Guid.NewGuid(),
            "shared-challenge",
            "v1",
            MfaChallengePurpose.LoginChallenge,
            "user-1",
            "stamp",
            "Email",
            "Email",
            "code",
            AttemptCount: 0,
            MaxAttempts: 5,
            ResendCount: 0,
            ResendAvailableAtUtc: now.AddSeconds(30),
            CreatedAtUtc: now,
            ExpiresAtUtc: now.AddMinutes(5));

    private static Task<TResult[]> RunConcurrentOperationsAsync<TResult>(
        IMfaChallengeStore first,
        IMfaChallengeStore second,
        Func<IMfaChallengeStore, int, Task<TResult>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 16).Select(async i =>
        {
            await gate.Task.WaitAsync(cancellationToken);
            return await operation(i % 2 == 0 ? first : second, i);
        }).ToArray();
        gate.SetResult();
        return Task.WhenAll(tasks);
    }

    private static RefreshTokenRecord CreateRefreshRecord(
        string hashHex,
        string sessionId,
        string userId,
        DateTimeOffset now) =>
        new(
            Guid.NewGuid(),
            hashHex,
            "hk-1",
            sessionId,
            userId,
            "stamp-1",
            "pwd",
            now,
            now.AddDays(7),
            now.AddDays(30),
            ConsumedAtUtc: null,
            ReplacedByTokenHash: null,
            RevokedAtUtc: null,
            RevocationReason: null);
}
