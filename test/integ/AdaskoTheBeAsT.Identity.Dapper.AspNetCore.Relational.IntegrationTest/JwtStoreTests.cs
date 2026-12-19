using System.Security.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Mfa;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Refresh;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Revocation;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational.IntegrationTest;

public sealed class JwtStoreTests
{
    private static readonly string[] OtherSession = ["other-session"];

    [Theory]
    [InlineData("Sqlite")]
    [InlineData("PostgreSql")]
    [InlineData("Oracle")]
    [InlineData("MySql")]
    [InlineData("MySqlConnector")]
    public async Task ProviderPersistsJwtStateAndSerializesCompetingWritesAsync(string provider)
    {
        if (!string.Equals(provider, "Sqlite", StringComparison.Ordinal))
        {
            Assert.SkipUnless(
                string.Equals(Environment.GetEnvironmentVariable("IDENTITY_JWT_TEST_CONTAINERS"), "1", StringComparison.Ordinal),
                "Set IDENTITY_JWT_TEST_CONTAINERS=1 to run server providers on a Linux Docker engine.");
        }

        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.StartAsync(provider, ct);
        await database.EnsureSchemaAsync(ct);
        var clock = new TestClock();
        await using var issuer = database.BuildIssuer(clock);
        await using var secondIssuer = database.BuildIssuer(clock);
        await using var validator = database.BuildValidator(clock);
        await ExerciseRefreshAsync(issuer, secondIssuer, clock.GetUtcNow(), ct);
        await ExerciseMfaAsync(issuer, secondIssuer, clock.GetUtcNow(), ct);
        await ExerciseRevocationAsync(issuer, validator, clock, ct);
        await ExerciseOpaqueAccessTokensAsync(issuer, validator, clock, ct);
        await ExerciseCatalogAsync(issuer, validator, database, ct);
    }

    [Theory]
    [InlineData("Sqlite", "SQLite")]
    [InlineData("PostgreSql", "PostgreSQL")]
    [InlineData("Oracle", "Oracle")]
    [InlineData("MySql", "MySql")]
    [InlineData("MySqlConnector", "MySql")]
    public async Task DefaultMigrationScriptMatchesSchemaHelperAsync(string provider, string dialect)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var stream = typeof(JwtStoreTests).Assembly.GetManifestResourceStream($"{dialect}.IdentityJwt.sql");
        using var reader = new StreamReader(stream!);
        var sql = (await reader.ReadToEndAsync(ct)).ReplaceLineEndings("\n").Trim();
        var oracle = string.Equals(dialect, "Oracle", StringComparison.Ordinal);
        var expected = TestDatabase.BuildStatements(provider)
            .Select(statement => statement.ReplaceLineEndings("\n") +
                (oracle && statement.StartsWith("BEGIN", StringComparison.Ordinal) ? "\n/" : ";"));
        sql.Should().Be(
            "-- Identity JWT runtime tables and default claim kinds (default provider options).\n\n" +
            string.Join("\n\n", expected) + (oracle ? "\n\nCOMMIT;" : string.Empty));
    }

    private static async Task ExerciseRefreshAsync(
        IServiceProvider issuer,
        IServiceProvider secondIssuer,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var store = issuer.GetRequiredService<IRefreshTokenStore>();
        var other = secondIssuer.GetRequiredService<IRefreshTokenStore>();
        var first = new RefreshTokenRecord(Guid.NewGuid(), "first", "key", "session", "user", "stamp", "pwd,mfa", now, now.AddMinutes(10), now.AddHours(1));
        await store.StoreAsync(first, ct);
        (await other.FindByHashAsync(first.TokenHash, ct)).Should().Be(first);
        var left = first with { Id = Guid.NewGuid(), TokenHash = "left" };
        var right = first with { Id = Guid.NewGuid(), TokenHash = "right" };
        var rotations = await RaceAsync(
            () => store.RotateAsync(first.TokenHash, left, now, ct),
            () => other.RotateAsync(first.TokenHash, right, now, ct),
            ct);
        var rotated = rotations.Should().ContainSingle(result => result.Status == RefreshTokenRotationStatus.Rotated).Which;
        rotations.Should().ContainSingle(result => result.Status == RefreshTokenRotationStatus.Replayed);
        ((await other.FindByHashAsync(rotated.ReplacementRecord!.TokenHash, ct))?.RevocationReason).Should().Be("refresh_token_replay");

        await store.StoreAsync(first with { TokenHash = "second", SessionId = "other-session" }, ct);
        (await other.RevokeAllUserSessionsAsync("user", now, "logout-all", ct)).Should().Equal(OtherSession);
        ((await store.FindByHashAsync("second", ct))?.RevocationReason).Should().Be("logout-all");
        await store.StoreAsync(first with { TokenHash = "expired-1", ExpiresAtUtc = now }, ct);
        await store.StoreAsync(first with { TokenHash = "expired-2", SessionExpiresAtUtc = now }, ct);
        (await store.PruneExpiredAsync(1, ct)).Should().Be(1);
        (await other.PruneExpiredAsync(1, ct)).Should().Be(1);
        (await store.PruneExpiredAsync(1, ct)).Should().Be(0);
    }

    private static async Task ExerciseMfaAsync(
        IServiceProvider issuer,
        IServiceProvider secondIssuer,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var store = issuer.GetRequiredService<IMfaChallengeStore>();
        var other = secondIssuer.GetRequiredService<IMfaChallengeStore>();
        var challenge = new MfaChallengeRecord(
            Guid.NewGuid(),
            "challenge",
            "key",
            MfaChallengePurpose.LoginChallenge,
            "user",
            SecurityStamp: null,
            "email",
            SelectedMethod: null,
            OtpCodeHash: null,
            0,
            3,
            0,
            ResendAvailableAtUtc: null,
            now,
            now.AddMinutes(10));
        await store.StoreAsync(challenge, ct);
        var attempts = await RaceAsync(
            () => store.IncrementAttemptAsync(challenge.TokenHash, now, ct),
            () => other.IncrementAttemptAsync(challenge.TokenHash, now, ct),
            ct);
        attempts.Should().OnlyContain(attempt => attempt.Status == MfaChallengeAttemptStatus.Allowed);
        ((await store.FindAsync(challenge.TokenHash, now, ct))?.AttemptCount).Should().Be(2);
        var resends = await RaceAsync(
            () => store.UpdateOtpStateAsync(challenge.TokenHash, "email", "hash-1", "key", 1, now.AddMinutes(1), now, ct),
            () => other.UpdateOtpStateAsync(challenge.TokenHash, "email", "hash-2", "key", 1, now.AddMinutes(1), now, ct),
            ct);
        resends.Should().ContainSingle(value => value);
        var consumes = await RaceAsync(
            () => store.ConsumeAsync(challenge.TokenHash, now, ct),
            () => other.ConsumeAsync(challenge.TokenHash, now, ct),
            ct);
        consumes.Should().ContainSingle(value => value);

        var replay = await RaceAsync(
            () => store.TryRecordUsedOtpAsync("otp", "key", "user", now, now.AddMinutes(1), ct),
            () => other.TryRecordUsedOtpAsync("otp", "key", "user", now, now.AddMinutes(1), ct),
            ct);
        replay.Should().ContainSingle(value => value);
        await store.StoreAsync(challenge with { TokenHash = "expired", ExpiresAtUtc = now }, ct);
        (await other.FindAsync("expired", now, ct)).Should().BeNull();
        (await other.PruneExpiredAsync(1, ct)).Should().Be(1);
        (await store.PruneExpiredAsync(1, ct)).Should().Be(0);
    }

    private static async Task ExerciseRevocationAsync(
        IServiceProvider issuer,
        IServiceProvider validator,
        TestClock clock,
        CancellationToken ct)
    {
        var store = issuer.GetRequiredService<ITokenRevocationStore>();
        var other = validator.GetRequiredService<ITokenRevocationStore>();
        var now = clock.GetUtcNow();
        var entry = new TokenRevocationEntry("test-issuer", RevocationSubjectType.Jti, "token", now, now.AddMinutes(1), Reason: "logout");
        await store.RevokeAsync(entry, ct);
        await store.RevokeAsync(entry with { SubjectType = RevocationSubjectType.SessionId, SubjectKey = "session" }, ct);
        await store.RevokeAsync(
            entry with
            {
                SubjectType = RevocationSubjectType.UserId,
                SubjectKey = "user",
                RevokedBeforeUtc = now,
                ExpiresAtUtc = now.AddMinutes(3),
            },
            ct);
        await store.RevokeAsync(
            entry with
            {
                SubjectType = RevocationSubjectType.UserId,
                SubjectKey = "user",
                RevokedBeforeUtc = now.AddMinutes(-1),
            },
            ct);
        (await other.IsRevokedAsync(new("test-issuer", "token", SessionId: null, UserId: null, now), ct)).Should().BeTrue();
        (await other.IsRevokedAsync(new("test-issuer", JwtId: null, "session", UserId: null, now), ct)).Should().BeTrue();
        (await other.IsRevokedAsync(new("another", "token", "session", "user", now), ct)).Should().BeFalse();
        (await other.IsRevokedAsync(new("test-issuer", JwtId: null, SessionId: null, "user", now.AddTicks(1)), ct)).Should().BeFalse();
        (await other.IsRevokedAsync(new("test-issuer", JwtId: null, SessionId: null, "user", IssuedAtUtc: null), ct)).Should().BeTrue();

        clock.Now = now.AddMinutes(1);
        (await other.IsRevokedAsync(new("test-issuer", "token", "session", UserId: null, now), ct)).Should().BeFalse();
        (await other.IsRevokedAsync(new("test-issuer", JwtId: null, SessionId: null, "user", now), ct)).Should().BeTrue();
        (await store.PruneExpiredAsync(1, ct)).Should().Be(1);
        (await other.PruneExpiredAsync(1, ct)).Should().Be(1);
        (await store.PruneExpiredAsync(1, ct)).Should().Be(0);
    }

    private static async Task ExerciseOpaqueAccessTokensAsync(
        IServiceProvider issuer,
        IServiceProvider validator,
        TestClock clock,
        CancellationToken ct)
    {
        var store = issuer.GetRequiredService<IOpaqueAccessTokenStore>();
        var other = validator.GetRequiredService<IOpaqueAccessTokenStore>();
        var now = clock.GetUtcNow();
        var record = new OpaqueAccessTokenRecord(
            Guid.NewGuid(),
            "opaque-hash-1",
            "hs3-256:k1",
            "jti-1",
            "sess-1",
            "user-1",
            "test-issuer",
            ["api"],
            ["pwd"],
            [new OpaqueAccessTokenClaim("sub", "user-1"), new OpaqueAccessTokenClaim("role", "admin")],
            now,
            now.AddMinutes(5));

        await store.StoreAsync(record, ct);
        var loaded = await other.FindByHashAsync(record.TokenHash, ct);
        loaded.Should().NotBeNull();
        loaded.JwtId.Should().Be("jti-1");
        loaded.Claims.Should().HaveCount(2);

        (await other.RevokeByJwtIdAsync("jti-1", now, "logout", ct)).Should().BeTrue();
        ((await store.FindByHashAsync(record.TokenHash, ct))?.RevocationReason).Should().Be("logout");

        await store.StoreAsync(record with { Id = Guid.NewGuid(), TokenHash = "opaque-hash-2", JwtId = "jti-2", SessionId = "sess-2" }, ct);
        (await store.RevokeSessionAsync("sess-2", now, "session_logout", ct)).Should().Be(1);
        ((await other.FindByHashAsync("opaque-hash-2", ct))?.RevocationReason).Should().Be("session_logout");

        await store.StoreAsync(record with { Id = Guid.NewGuid(), TokenHash = "opaque-hash-3", JwtId = "jti-3", SessionId = "sess-3", UserId = "user-2" }, ct);
        (await other.RevokeAllUserTokensAsync("user-2", now, "logout_all", ct)).Should().Be(1);
        ((await store.FindByHashAsync("opaque-hash-3", ct))?.RevocationReason).Should().Be("logout_all");

        await store.StoreAsync(record with { Id = Guid.NewGuid(), TokenHash = "opaque-expired", JwtId = "jti-exp", ExpiresAtUtc = now }, ct);
        (await store.PruneExpiredAsync(10, ct)).Should().Be(1);
        (await other.FindByHashAsync("opaque-expired", ct)).Should().BeNull();
    }

    private static async Task ExerciseCatalogAsync(
        IServiceProvider issuer,
        IServiceProvider validator,
        TestDatabase database,
        CancellationToken ct)
    {
        var catalog = issuer.GetRequiredService<IJwtClaimCatalogStore>();
        (await catalog.GetClaimKindsAsync(includeInactive: false, ct)).Count.Should().Be(3);
        var frontend = await catalog.UpsertClaimKindAsync(new(IdentityClaimKindNames.FrontendClaim, "custom", IncludeInAccessToken: true), ct);
        await database.EnsureSchemaAsync(ct);
        (await catalog.GetClaimKindsAsync(includeInactive: false, ct)).Should().Contain(frontend);
        var first = await catalog.UpsertClaimDefinitionAsync(new(frontend.Name, "sample"), ct);
        await catalog.UpsertClaimDefinitionAsync(new(IdentityClaimKindNames.BackendClaim, "permission"), ct);
        var filtered = await catalog.FilterAccessTokenClaimsAsync(
            [new("sample", "1"), new("sample", "1"), new("permission", "read"), new("unknown", "3")],
            allowedKindNames: null,
            ct);
        filtered.Should().ContainSingle().Which.Type.Should().Be("sample");

        await database.SeedIdentityClaimsAsync(ct);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new("sub", database.UserId)], "test"));
        var transformation = validator.GetRequiredService<IClaimsTransformation>();
        var enriched = await transformation.TransformAsync(principal);
        enriched.FindAll("sample").Should().ContainSingle().Which.Value.Should().Be("1");
        enriched.FindAll("permission").Should().ContainSingle().Which.Value.Should().Be("read");
        (await transformation.TransformAsync(enriched)).Should().BeSameAs(enriched);

        var inactive = await catalog.UpsertClaimDefinitionAsync(new(frontend.Name, "SAMPLE", IsActive: false), ct);
        inactive.Id.Should().Be(first.Id);
        (await catalog.GetClaimDefinitionsAsync(frontend.Name, includeInactive: false, ct)).Should().BeEmpty();
        (await catalog.GetClaimDefinitionsAsync(frontend.Name, includeInactive: true, ct)).Should().ContainSingle();
    }

    private static Task<T[]> RaceAsync<T>(Func<Task<T>> first, Func<Task<T>> second, CancellationToken ct)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var left = Task.Run(() => RunAsync(first), ct);
        var right = Task.Run(() => RunAsync(second), ct);
        start.SetResult();
        return Task.WhenAll(left, right);

        async Task<T> RunAsync(Func<Task<T>> action)
        {
            ArgumentNullException.ThrowIfNull(action);
            await start.Task.WaitAsync(ct);
            return await action();
        }
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
