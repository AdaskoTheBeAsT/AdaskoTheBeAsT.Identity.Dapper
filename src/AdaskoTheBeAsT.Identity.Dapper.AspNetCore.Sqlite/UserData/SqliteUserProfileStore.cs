using System.Text;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.UserData;

internal sealed class SqliteUserProfileStore<TKey, TProfile>(
    IIdentityDbConnectionProvider<SqliteConnection> connectionProvider,
    Func<TProfile, bool> validate,
    int schemaVersion,
    Func<int, JsonElement, TProfile>? readOlderProfile) : IUserProfileStore<TKey, TProfile>
    where TKey : notnull
    where TProfile : class
{
    private const int MaxProfileBytes = 64 * 1024;

    public async Task<UserProfile<TProfile>?> GetAsync(TKey userId, CancellationToken cancellationToken = default)
    {
        var connection = await SqliteUserDataConnection.OpenAsync(connectionProvider, cancellationToken).ConfigureAwait(false);
        await using var disposeConnection = connection.ConfigureAwait(false);
        const string sql = "SELECT ProfileJson, SchemaVersion, Revision, UpdatedAt FROM identity_user_profiles WHERE UserId = @UserId";
        var row = await connection.QuerySingleOrDefaultAsync<ProfileRow>(new CommandDefinition(
            sql, new { UserId = SqliteUserDataConnection.UserKey(userId) }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var storedVersion = checked((int)row.SchemaVersion);
        TProfile profile;
        if (storedVersion == schemaVersion)
        {
            profile = JsonSerializer.Deserialize<TProfile>(row.ProfileJson)
                ?? throw new JsonException("The stored profile is null.");
        }
        else if (storedVersion < schemaVersion)
        {
            using var document = JsonDocument.Parse(row.ProfileJson);
            profile = readOlderProfile?.Invoke(storedVersion, document.RootElement)
                ?? throw new InvalidOperationException("No reader is configured for the stored profile schema version.");
        }
        else
        {
            throw new InvalidOperationException("The stored profile is newer than the configured schema version.");
        }

        return new(profile, storedVersion, Guid.Parse(row.Revision), DateTimeOffset.FromUnixTimeMilliseconds(row.UpdatedAt));
    }

    public async Task<ProfileSaveResult<TProfile>> SaveAsync(
        TKey userId,
        TProfile profile,
        Guid? expectedRevision,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (profile is null || expectedRevision == Guid.Empty || validate?.Invoke(profile) != true)
        {
            return new(UserDataStatus.InvalidInput);
        }

        var json = JsonSerializer.Serialize(profile);
        if (Encoding.UTF8.GetByteCount(json) > MaxProfileBytes)
        {
            return new(UserDataStatus.InvalidInput);
        }

        const string insert = """
            INSERT INTO identity_user_profiles (UserId, ProfileJson, SchemaVersion, Revision, UpdatedAt)
            SELECT Id, @ProfileJson, @SchemaVersion, @Revision, @UpdatedAt FROM aspnetusers WHERE Id = @UserId
            ON CONFLICT (UserId) DO NOTHING
            """;
        const string update = """
            UPDATE identity_user_profiles
            SET ProfileJson = @ProfileJson, SchemaVersion = @SchemaVersion, Revision = @Revision, UpdatedAt = @UpdatedAt
            WHERE UserId = @UserId AND Revision = @ExpectedRevision AND SchemaVersion <= @SchemaVersion
            """;
        var revision = Guid.NewGuid();
        var updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var connection = await SqliteUserDataConnection.OpenAsync(connectionProvider, cancellationToken).ConfigureAwait(false);
        await using var disposeConnection = connection.ConfigureAwait(false);
        var written = await connection.ExecuteAsync(new CommandDefinition(
            expectedRevision.HasValue ? update : insert,
            new
            {
                UserId = SqliteUserDataConnection.UserKey(userId),
                ProfileJson = json,
                SchemaVersion = schemaVersion,
                Revision = revision.ToString("D"),
                ExpectedRevision = expectedRevision?.ToString("D"),
                UpdatedAt = updatedAt,
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return written == 0
            ? new(UserDataStatus.Conflict)
            : new(UserDataStatus.Success, new(profile, schemaVersion, revision, DateTimeOffset.FromUnixTimeMilliseconds(updatedAt)));
    }

    private sealed record ProfileRow(string ProfileJson, long SchemaVersion, string Revision, long UpdatedAt);
}
