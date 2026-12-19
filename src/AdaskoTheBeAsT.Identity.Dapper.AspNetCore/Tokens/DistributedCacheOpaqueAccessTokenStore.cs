using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Distributed;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

public sealed class DistributedCacheOpaqueAccessTokenStore : IOpaqueAccessTokenStore
{
    private const string CacheKeyPrefix = "idjwt:oat:";
    private const string JwtIdIndexPrefix = "idjwt:oat:jti:";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly IDistributedCache _cache;
    private readonly TimeProvider _timeProvider;

    public DistributedCacheOpaqueAccessTokenStore(
        IDistributedCache cache,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _cache = cache;
        _timeProvider = timeProvider;
    }

    public async Task StoreAsync(
        OpaqueAccessTokenRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var nowUtc = _timeProvider.GetUtcNow();
        if (record.ExpiresAtUtc <= nowUtc)
        {
            return;
        }

        var key = ComputeCacheKey(record.TokenHash);
        var json = JsonSerializer.Serialize(record, SerializerOptions);
        var options = new DistributedCacheEntryOptions
        {
            AbsoluteExpiration = record.ExpiresAtUtc,
        };

        await _cache.SetStringAsync(key, json, options, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(record.JwtId))
        {
            var jtiKey = ComputeJwtIdIndexKey(record.JwtId);
            await _cache.SetStringAsync(jtiKey, record.TokenHash, options, cancellationToken).ConfigureAwait(false);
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

        var key = ComputeCacheKey(tokenHash);
        var raw = await _cache.GetStringAsync(key, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        return JsonSerializer.Deserialize<OpaqueAccessTokenRecord>(raw, SerializerOptions);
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

        var jtiKey = ComputeJwtIdIndexKey(jwtId);
        var tokenHash = await _cache.GetStringAsync(jtiKey, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return false;
        }

        var existing = await FindByHashAsync(tokenHash, cancellationToken).ConfigureAwait(false);
        if (existing == null || existing.RevokedAtUtc.HasValue)
        {
            return false;
        }

        var revoked = existing with
        {
            RevokedAtUtc = nowUtc,
            RevocationReason = reason,
        };
        if (revoked.ExpiresAtUtc <= _timeProvider.GetUtcNow())
        {
            await _cache.RemoveAsync(ComputeCacheKey(tokenHash), cancellationToken).ConfigureAwait(false);
            return true;
        }

        await _cache.SetStringAsync(
                ComputeCacheKey(tokenHash),
                JsonSerializer.Serialize(revoked, SerializerOptions),
                new DistributedCacheEntryOptions { AbsoluteExpiration = revoked.ExpiresAtUtc },
                cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    public Task<int> RevokeSessionAsync(
        string sessionId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        // IDistributedCache has no secondary index by SessionId; revocation is enforced immediately via ITokenRevocationStore.
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(0);
    }

    public Task<int> RevokeAllUserTokensAsync(
        string userId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        // IDistributedCache has no secondary index by UserId; revocation is enforced immediately via ITokenRevocationStore.
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(0);
    }

    public Task<int> PruneExpiredAsync(
        int batchSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(0);
    }

    internal static string ComputeCacheKey(string tokenHash)
    {
        var digestHex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tokenHash)));
        return string.Concat(CacheKeyPrefix, digestHex);
    }

    internal static string ComputeJwtIdIndexKey(string jwtId)
    {
        var digestHex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(jwtId)));
        return string.Concat(JwtIdIndexPrefix, digestHex);
    }
}
