using System;
using System.Data;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.UserData;

internal sealed class SqlServerUserProfileStore<TKey, TProfile> : IUserProfileStore<TKey, TProfile>
    where TKey : notnull
    where TProfile : class
{
    private const int MaxProfileBytes = 64 * 1024;

    private readonly IIdentityDbConnectionProvider<SqlConnection> _connectionProvider;
    private readonly SqlServerUserDataConfig _config;
    private readonly Func<TProfile, bool> _validate;
    private readonly int _schemaVersion;
    private readonly Func<int, JsonElement, TProfile>? _readOlderProfile;
    private readonly string _selectSql;
    private readonly string _updateSql;
    private readonly string _insertSql;

    public SqlServerUserProfileStore(
        IIdentityDbConnectionProvider<SqlConnection> connectionProvider,
        SqlServerUserDataConfig config,
        Func<TProfile, bool> validate,
        int schemaVersion,
        Func<int, JsonElement, TProfile>? readOlderProfile)
    {
        ArgumentNullException.ThrowIfNull(connectionProvider);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(validate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schemaVersion);
        _connectionProvider = connectionProvider;
        _config = config;
        _validate = validate;
        _schemaVersion = schemaVersion;
        _readOlderProfile = readOlderProfile;
        _selectSql = $"SELECT [ProfileJson], [SchemaVersion], [Revision], [UpdatedAt] FROM {config.ProfilesTable} WHERE [UserId] = @UserId;";
        _updateSql = $"""
            UPDATE {config.ProfilesTable}
            SET [ProfileJson] = @ProfileJson,
                [SchemaVersion] = @SchemaVersion,
                [Revision] = @Revision,
                [UpdatedAt] = @UpdatedAt
            WHERE [UserId] = @UserId
              AND [Revision] = @ExpectedRevision
              AND [SchemaVersion] <= @SchemaVersion;
            """;
        _insertSql = $"""
            INSERT INTO {config.ProfilesTable} ([UserId], [ProfileJson], [SchemaVersion], [Revision], [UpdatedAt])
            SELECT u.[Id], @ProfileJson, @SchemaVersion, @Revision, @UpdatedAt
            FROM {config.UsersTable} u WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
            WHERE u.[Id] = @UserId
              AND NOT EXISTS (
                  SELECT 1 FROM {config.ProfilesTable} p WITH (UPDLOCK, HOLDLOCK)
                  WHERE p.[UserId] = u.[Id]);
            """;
    }

    public async Task<UserProfile<TProfile>?> GetAsync(TKey userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var row = await connection.QuerySingleOrDefaultAsync<ProfileRow>(new CommandDefinition(
                _selectSql,
                new { UserId = _config.ConvertUserKey(userId) },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (row is null)
            {
                return null;
            }

            var profile = DeserializeProfile(row.ProfileJson, row.SchemaVersion);
            return new UserProfile<TProfile>(
                profile,
                row.SchemaVersion,
                row.Revision,
                DateTimeOffset.FromUnixTimeMilliseconds(row.UpdatedAt));
        }
    }

    public async Task<ProfileSaveResult<TProfile>> SaveAsync(
        TKey userId,
        TProfile profile,
        Guid? expectedRevision,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (profile is null || expectedRevision == Guid.Empty || !_validate(profile))
        {
            return new ProfileSaveResult<TProfile>(UserDataStatus.InvalidInput);
        }

        var json = JsonSerializer.Serialize(profile);
        if (Encoding.UTF8.GetByteCount(json) > MaxProfileBytes)
        {
            return new ProfileSaveResult<TProfile>(UserDataStatus.InvalidInput);
        }

        var revision = Guid.NewGuid();
        var updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var userKey = _config.ConvertUserKey(userId);
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var written = expectedRevision is Guid expected
                ? await UpdateProfileAsync(connection, userKey, json, revision, expected, updatedAt, cancellationToken).ConfigureAwait(false)
                : await InsertProfileAsync(connection, userKey, json, revision, updatedAt, cancellationToken).ConfigureAwait(false);

            return written == 0
                ? new ProfileSaveResult<TProfile>(UserDataStatus.Conflict)
                : new ProfileSaveResult<TProfile>(
                    UserDataStatus.Success,
                    new UserProfile<TProfile>(profile, _schemaVersion, revision, DateTimeOffset.FromUnixTimeMilliseconds(updatedAt)));
        }
    }

    private Task<int> UpdateProfileAsync(
        SqlConnection connection,
        object userKey,
        string json,
        Guid revision,
        Guid expected,
        long updatedAt,
        CancellationToken cancellationToken) =>
        connection.ExecuteAsync(new CommandDefinition(
            _updateSql,
            new
            {
                UserId = userKey,
                ProfileJson = json,
                SchemaVersion = _schemaVersion,
                Revision = revision,
                ExpectedRevision = expected,
                UpdatedAt = updatedAt,
            },
            cancellationToken: cancellationToken));

    private async Task<int> InsertProfileAsync(
        SqlConnection connection,
        object userKey,
        string json,
        Guid revision,
        long updatedAt,
        CancellationToken cancellationToken)
    {
        var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            var written = await connection.ExecuteAsync(new CommandDefinition(
                _insertSql,
                new
                {
                    UserId = userKey,
                    ProfileJson = json,
                    SchemaVersion = _schemaVersion,
                    Revision = revision,
                    UpdatedAt = updatedAt,
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return written;
        }
    }

    private async Task<SqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = _connectionProvider.Provide();
        try
        {
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private TProfile DeserializeProfile(string json, int storedVersion)
    {
        if (storedVersion == _schemaVersion)
        {
            return JsonSerializer.Deserialize<TProfile>(json)
                ?? throw new JsonException("The stored profile is null.");
        }

        if (storedVersion < _schemaVersion)
        {
            using var document = JsonDocument.Parse(json);
            return _readOlderProfile?.Invoke(storedVersion, document.RootElement)
                ?? throw new InvalidOperationException("No reader is configured for the stored profile schema version.");
        }

        throw new InvalidOperationException("The stored profile is newer than the configured schema version.");
    }

    private sealed record ProfileRow(string ProfileJson, int SchemaVersion, Guid Revision, long UpdatedAt);
}
