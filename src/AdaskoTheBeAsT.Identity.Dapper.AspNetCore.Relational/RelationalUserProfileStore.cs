using System.Globalization;
using System.Text;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;

internal sealed class RelationalUserProfileStore<TKey, TProfile>(
    RelationalUserDataDatabase database,
    Func<TProfile, bool> validate,
    int schemaVersion,
    Func<int, JsonElement, TProfile>? readOlderProfile) : IUserProfileStore<TKey, TProfile>
    where TKey : notnull
    where TProfile : class
{
    private const int MaxProfileBytes = 64 * 1024;

    public async Task<UserProfile<TProfile>?> GetAsync(TKey userId, CancellationToken cancellationToken = default)
    {
        var key = database.Config.ConvertUserKey(userId);
        var sql = $"SELECT ProfileJson, SchemaVersion, Revision, UpdatedAt FROM {database.Config.ProfilesTable} WHERE UserId = @p0";
        var rows = await database.ReadAsync(
            session => session.QueryAsync(
                sql,
                static reader => new ProfileRow(
                    reader.GetString(0),
                    Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture),
                    ReadGuid(reader, 2),
                    Convert.ToInt64(reader.GetValue(3), CultureInfo.InvariantCulture)),
                key),
            cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return null;
        }

        var row = rows[0];
        var profile = DeserializeProfile(row.ProfileJson, row.SchemaVersion);
        return new(profile, row.SchemaVersion, row.Revision, DateTimeOffset.FromUnixTimeMilliseconds(row.UpdatedAt));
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

        var key = database.Config.ConvertUserKey(userId);
        var revision = Guid.NewGuid();
        var revisionText = revision.ToString("D");
        var updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var payload = new JsonPayload(json);

        var written = expectedRevision is Guid expected
            ? await UpdateProfileAsync(key, payload, revisionText, updatedAt, expected, cancellationToken).ConfigureAwait(false)
            : await InsertProfileAsync(key, payload, revisionText, updatedAt, cancellationToken).ConfigureAwait(false);

        return written == 0
            ? new(UserDataStatus.Conflict)
            : new(UserDataStatus.Success, new(profile, schemaVersion, revision, DateTimeOffset.FromUnixTimeMilliseconds(updatedAt)));
    }

    private static Guid ReadGuid(System.Data.Common.DbDataReader reader, int ordinal) =>
        reader.GetValue(ordinal) switch
        {
            Guid guid => guid,
            string text => Guid.Parse(text),
            var value => Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
        };

    private Task<int> UpdateProfileAsync(
        object key,
        JsonPayload payload,
        string revisionText,
        long updatedAt,
        Guid expected,
        CancellationToken cancellationToken)
    {
        var updateSql = $"""
            UPDATE {database.Config.ProfilesTable}
            SET ProfileJson = @p1, SchemaVersion = @p2, Revision = @p3, UpdatedAt = @p4
            WHERE UserId = @p0 AND Revision = @p5 AND SchemaVersion <= @p2
            """;
        return database.ExecuteAsync(
            updateSql,
            cancellationToken,
            key,
            payload,
            schemaVersion,
            revisionText,
            updatedAt,
            expected.ToString("D"));
    }

    private Task<int> InsertProfileAsync(
        object key,
        JsonPayload payload,
        string revisionText,
        long updatedAt,
        CancellationToken cancellationToken)
    {
        if (database.Dialect.IsOracle)
        {
            return database.WriteOwnerAsync(
                key,
                (session, ownerExists) =>
                {
                    if (!ownerExists)
                    {
                        return Task.FromResult(0);
                    }

                    var insertSql = $"""
                        INSERT INTO {database.Config.ProfilesTable} (UserId, ProfileJson, SchemaVersion, Revision, UpdatedAt)
                        SELECT Id, @p1, @p2, @p3, @p4 FROM {database.Config.UsersTable}
                        WHERE Id = @p0
                          AND NOT EXISTS (SELECT 1 FROM {database.Config.ProfilesTable} WHERE UserId = @p0)
                        """;
                    return session.ExecuteAsync(insertSql, key, payload, schemaVersion, revisionText, updatedAt);
                },
                cancellationToken);
        }

        var sql = database.Dialect.IsMySql
            ? $"""
                INSERT IGNORE INTO {database.Config.ProfilesTable} (UserId, ProfileJson, SchemaVersion, Revision, UpdatedAt)
                SELECT Id, @p1, @p2, @p3, @p4 FROM {database.Config.UsersTable} WHERE Id = @p0
                """
            : $"""
                INSERT INTO {database.Config.ProfilesTable} (UserId, ProfileJson, SchemaVersion, Revision, UpdatedAt)
                SELECT Id, @p1, @p2, @p3, @p4 FROM {database.Config.UsersTable} WHERE Id = @p0
                ON CONFLICT (UserId) DO NOTHING
                """;
        return database.ExecuteAsync(sql, cancellationToken, key, payload, schemaVersion, revisionText, updatedAt);
    }

    private TProfile DeserializeProfile(string json, int storedVersion)
    {
        if (storedVersion == schemaVersion)
        {
            return JsonSerializer.Deserialize<TProfile>(json)
                ?? throw new JsonException("The stored profile is null.");
        }

        if (storedVersion < schemaVersion)
        {
            using var document = JsonDocument.Parse(json);
            return readOlderProfile?.Invoke(storedVersion, document.RootElement)
                ?? throw new InvalidOperationException("No reader is configured for the stored profile schema version.");
        }

        throw new InvalidOperationException("The stored profile is newer than the configured schema version.");
    }

    private sealed record ProfileRow(string ProfileJson, int SchemaVersion, Guid Revision, long UpdatedAt);
}
