using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Internal;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using Dapper;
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

    public async Task StoreAsync(
        OpaqueAccessTokenRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var table = GetQualifiedTable();
        var sql = BuildUpsertSql(table);

        var connection = _connectionFactory.CreateConnection();
        await using (connection.ConfigureAwait(false))
        {
            await SqlServerJwtConnectionFactory.EnsureOpenAsync(connection, cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync(
                    new CommandDefinition(sql, ToParameters(record), cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }
    }

    public async Task<OpaqueAccessTokenRecord?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return null;
        }

        var table = GetQualifiedTable();
        var sql = BuildSelectByHashSql(table);

        var connection = _connectionFactory.CreateConnection();
        await using (connection.ConfigureAwait(false))
        {
            await SqlServerJwtConnectionFactory.EnsureOpenAsync(connection, cancellationToken).ConfigureAwait(false);
            var row = await connection.QuerySingleOrDefaultAsync<OpaqueAccessTokenRow>(
                    new CommandDefinition(sql, new { TokenHash = tokenHash }, cancellationToken: cancellationToken))
                .ConfigureAwait(false);

            return row?.ToRecord();
        }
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

        var table = GetQualifiedTable();
        var sql = BuildRevokeByJwtIdSql(table);

        var connection = _connectionFactory.CreateConnection();
        await using (connection.ConfigureAwait(false))
        {
            await SqlServerJwtConnectionFactory.EnsureOpenAsync(connection, cancellationToken).ConfigureAwait(false);
            var affected = await connection.ExecuteAsync(
                    new CommandDefinition(
                        sql,
                        new { JwtId = jwtId, NowUtc = nowUtc, Reason = reason },
                        cancellationToken: cancellationToken))
                .ConfigureAwait(false);

            return affected > 0;
        }
    }

    public async Task<int> RevokeSessionAsync(
        string sessionId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return 0;
        }

        var table = GetQualifiedTable();
        var sql = BuildRevokeSessionSql(table);

        var connection = _connectionFactory.CreateConnection();
        await using (connection.ConfigureAwait(false))
        {
            await SqlServerJwtConnectionFactory.EnsureOpenAsync(connection, cancellationToken).ConfigureAwait(false);
            return await connection.ExecuteAsync(
                    new CommandDefinition(
                        sql,
                        new { SessionId = sessionId, NowUtc = nowUtc, Reason = reason },
                        cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }
    }

    public async Task<int> RevokeAllUserTokensAsync(
        string userId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return 0;
        }

        var table = GetQualifiedTable();
        var sql = BuildRevokeUserTokensSql(table);

        var connection = _connectionFactory.CreateConnection();
        await using (connection.ConfigureAwait(false))
        {
            await SqlServerJwtConnectionFactory.EnsureOpenAsync(connection, cancellationToken).ConfigureAwait(false);
            return await connection.ExecuteAsync(
                    new CommandDefinition(
                        sql,
                        new { UserId = userId, NowUtc = nowUtc, Reason = reason },
                        cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }
    }

    public async Task<int> PruneExpiredAsync(
        int batchSize,
        CancellationToken cancellationToken)
    {
        if (batchSize <= 0)
        {
            return 0;
        }

        var table = GetQualifiedTable();
        var nowUtc = _timeProvider.GetUtcNow();
        var sql = BuildPruneSql(table);

        var connection = _connectionFactory.CreateConnection();
        await using (connection.ConfigureAwait(false))
        {
            await SqlServerJwtConnectionFactory.EnsureOpenAsync(connection, cancellationToken).ConfigureAwait(false);
            return await connection.ExecuteAsync(
                    new CommandDefinition(
                        sql,
                        new { BatchSize = batchSize, NowUtc = nowUtc },
                        cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }
    }

    private static string BuildSelectByHashSql(string table) =>
        $"SELECT TOP (1) {ColumnsList} FROM {table} WHERE [TokenHash] = @TokenHash;";

    private static string BuildRevokeByJwtIdSql(string table) =>
        $"UPDATE {table} SET [RevokedAtUtc] = @NowUtc, [RevocationReason] = @Reason WHERE [JwtId] = @JwtId AND [RevokedAtUtc] IS NULL;";

    private static string BuildRevokeSessionSql(string table) =>
        $"UPDATE {table} SET [RevokedAtUtc] = @NowUtc, [RevocationReason] = @Reason WHERE [SessionId] = @SessionId AND [RevokedAtUtc] IS NULL;";

    private static string BuildRevokeUserTokensSql(string table) =>
        $"UPDATE {table} SET [RevokedAtUtc] = @NowUtc, [RevocationReason] = @Reason WHERE [UserId] = @UserId AND [RevokedAtUtc] IS NULL;";

    private static string BuildPruneSql(string table) =>
        $"DELETE TOP (@BatchSize) FROM {table} WHERE [ExpiresAtUtc] <= @NowUtc;";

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
