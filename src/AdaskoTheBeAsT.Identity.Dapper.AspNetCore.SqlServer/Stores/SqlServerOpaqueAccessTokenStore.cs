using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Internal;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using Microsoft.Extensions.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Stores;

public sealed class SqlServerOpaqueAccessTokenStore : IOpaqueAccessTokenStore
{
    private const string ColumnsList =
        "[Id], [TokenHash], [HashKeyId], [JwtId], [SessionId], [UserId], [Issuer], " +
        "[AudiencesJson], [AuthenticationMethods], [ClaimsJson], [IssuedAtUtc], [ExpiresAtUtc], [RevokedAtUtc], [RevocationReason]";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly ISqlServerJwtConnectionFactory _connectionFactory;
    private readonly IOptionsMonitor<IdentityJwtSqlServerOptions> _optionsMonitor;
    private readonly TimeProvider _timeProvider;

    public SqlServerOpaqueAccessTokenStore(
        ISqlServerJwtConnectionFactory connectionFactory,
        IOptionsMonitor<IdentityJwtSqlServerOptions> optionsMonitor,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _connectionFactory = connectionFactory;
        _optionsMonitor = optionsMonitor;
        _timeProvider = timeProvider;
    }

    public Task StoreAsync(
        OpaqueAccessTokenRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        return SqlServerStoreExecutor.ExecuteAsync(
            _connectionFactory,
            BuildUpsertSql(GetQualifiedTable()),
            ToParameters(record),
            cancellationToken);
    }

    public async Task<OpaqueAccessTokenRecord?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return null;
        }

        var row = await SqlServerStoreExecutor.QuerySingleOrDefaultAsync<OpaqueAccessTokenRow>(
                _connectionFactory,
                BuildSelectByHashSql(GetQualifiedTable()),
                new { TokenHash = tokenHash },
                cancellationToken)
            .ConfigureAwait(false);

        return row?.ToRecord();
    }

    public async Task<bool> RevokeByJwtIdAsync(
        string jwtId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(jwtId))
        {
            return false;
        }

        var affected = await SqlServerStoreExecutor.ExecuteAsync(
                _connectionFactory,
                BuildRevokeByJwtIdSql(GetQualifiedTable()),
                new { JwtId = jwtId, NowUtc = nowUtc, Reason = reason },
                cancellationToken)
            .ConfigureAwait(false);

        return affected > 0;
    }

    public Task<int> RevokeSessionAsync(
        string sessionId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken) =>
        SqlServerStoreExecutor.RevokeSessionAsync(
            _connectionFactory,
            GetQualifiedTable(),
            sessionId,
            nowUtc,
            reason,
            cancellationToken);

    public Task<int> RevokeAllUserTokensAsync(
        string userId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Task.FromResult(0);
        }

        return SqlServerStoreExecutor.ExecuteAsync(
            _connectionFactory,
            BuildRevokeUserTokensSql(GetQualifiedTable()),
            new { UserId = userId, NowUtc = nowUtc, Reason = reason },
            cancellationToken);
    }

    public Task<int> PruneExpiredAsync(
        int batchSize,
        CancellationToken cancellationToken) =>
        SqlServerStoreExecutor.PruneExpiredAsync(
            _connectionFactory,
            _timeProvider,
            SqlServerStoreExecutor.BuildExpiresAtPruneSql(GetQualifiedTable()),
            batchSize,
            cancellationToken);

    private static string BuildSelectByHashSql(string table) =>
        $"SELECT TOP (1) {ColumnsList} FROM {table} WHERE [TokenHash] = @TokenHash;";

    private static string BuildRevokeByJwtIdSql(string table) =>
        $"UPDATE {table} SET [RevokedAtUtc] = @NowUtc, [RevocationReason] = @Reason WHERE [JwtId] = @JwtId AND [RevokedAtUtc] IS NULL;";

    private static string BuildRevokeUserTokensSql(string table) =>
        $"UPDATE {table} SET [RevokedAtUtc] = @NowUtc, [RevocationReason] = @Reason WHERE [UserId] = @UserId AND [RevokedAtUtc] IS NULL;";

    private static string BuildUpsertSql(string table) =>
        $"""
        MERGE {table} WITH (HOLDLOCK) AS target
        USING (SELECT @TokenHash AS [TokenHash]) AS source
        ON target.[TokenHash] = source.[TokenHash]
        WHEN MATCHED THEN
            UPDATE SET
                [Id] = @Id,
                [HashKeyId] = @HashKeyId,
                [JwtId] = @JwtId,
                [SessionId] = @SessionId,
                [UserId] = @UserId,
                [Issuer] = @Issuer,
                [AudiencesJson] = @AudiencesJson,
                [AuthenticationMethods] = @AuthenticationMethods,
                [ClaimsJson] = @ClaimsJson,
                [IssuedAtUtc] = @IssuedAtUtc,
                [ExpiresAtUtc] = @ExpiresAtUtc,
                [RevokedAtUtc] = @RevokedAtUtc,
                [RevocationReason] = @RevocationReason
        WHEN NOT MATCHED THEN
            INSERT ({ColumnsList})
            VALUES (@Id, @TokenHash, @HashKeyId, @JwtId, @SessionId, @UserId, @Issuer, @AudiencesJson, @AuthenticationMethods, @ClaimsJson, @IssuedAtUtc, @ExpiresAtUtc, @RevokedAtUtc, @RevocationReason);
        """;

    private static object ToParameters(OpaqueAccessTokenRecord record) =>
        new
        {
            record.Id,
            record.TokenHash,
            record.HashKeyId,
            record.JwtId,
            record.SessionId,
            record.UserId,
            record.Issuer,
            AudiencesJson = JsonSerializer.Serialize(record.Audiences, SerializerOptions),
            AuthenticationMethods = string.Join(',', record.AuthenticationMethods),
            ClaimsJson = JsonSerializer.Serialize(record.Claims, SerializerOptions),
            record.IssuedAtUtc,
            record.ExpiresAtUtc,
            record.RevokedAtUtc,
            record.RevocationReason,
        };

    private string GetQualifiedTable()
    {
        var options = _optionsMonitor.CurrentValue;
        return SqlIdentifierValidator.QuoteQualifiedTable(options.SchemaName, options.OpaqueAccessTokensTableName);
    }

    internal sealed class OpaqueAccessTokenRow
    {
        public Guid Id { get; set; }

        public string TokenHash { get; set; } = string.Empty;

        public string HashKeyId { get; set; } = string.Empty;

        public string JwtId { get; set; } = string.Empty;

        public string SessionId { get; set; } = string.Empty;

        public string UserId { get; set; } = string.Empty;

        public string Issuer { get; set; } = string.Empty;

        public string AudiencesJson { get; set; } = "[]";

        public string AuthenticationMethods { get; set; } = string.Empty;

        public string ClaimsJson { get; set; } = "[]";

        public DateTimeOffset IssuedAtUtc { get; set; }

        public DateTimeOffset ExpiresAtUtc { get; set; }

        public DateTimeOffset? RevokedAtUtc { get; set; }

        public string? RevocationReason { get; set; }

        public OpaqueAccessTokenRecord ToRecord()
        {
            var audiences = JsonSerializer.Deserialize<string[]>(AudiencesJson, SerializerOptions) ?? [];
            var amr = AuthenticationMethods
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var claims = JsonSerializer.Deserialize<OpaqueAccessTokenClaim[]>(ClaimsJson, SerializerOptions) ?? [];

            return new OpaqueAccessTokenRecord(
                Id,
                TokenHash.TrimEnd(),
                HashKeyId,
                JwtId,
                SessionId,
                UserId,
                Issuer,
                audiences,
                amr,
                claims,
                IssuedAtUtc,
                ExpiresAtUtc,
                RevokedAtUtc,
                RevocationReason);
        }
    }
}
