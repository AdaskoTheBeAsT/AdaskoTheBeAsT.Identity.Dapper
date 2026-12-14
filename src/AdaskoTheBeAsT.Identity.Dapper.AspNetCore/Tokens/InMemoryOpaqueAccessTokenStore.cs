using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

public sealed class InMemoryOpaqueAccessTokenStore : IOpaqueAccessTokenStore
{
    private readonly int _capacity;
    private readonly TimeProvider _timeProvider;
    private readonly System.Threading.Lock _sync = new();
    private readonly Dictionary<string, LinkedListNode<OpaqueAccessTokenRecord>> _byHash = new(StringComparer.Ordinal);
    private readonly LinkedList<OpaqueAccessTokenRecord> _issuanceOrder = new();

    [ActivatorUtilitiesConstructor]
    public InMemoryOpaqueAccessTokenStore(
        TimeProvider timeProvider,
        IOptions<IdentityJwtValidationOptions>? options = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        var configured = options?.Value.InMemoryOpaqueAccessTokenCapacity ?? 50_000;
        if (configured <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Opaque access token capacity must be positive.");
        }

        _capacity = configured;
    }

    public Task StoreAsync(
        OpaqueAccessTokenRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            PruneExpiredInternal(_timeProvider.GetUtcNow(), maxToRemove: 64);
            StoreInternal(record);
        }

        return Task.CompletedTask;
    }

    public Task<OpaqueAccessTokenRecord?> FindByHashAsync(
        string tokenHash,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return Task.FromResult<OpaqueAccessTokenRecord?>(null);
        }

        lock (_sync)
        {
            return Task.FromResult(_byHash.TryGetValue(tokenHash, out var node) ? node.Value : null);
        }
    }

    public Task<bool> RevokeByJwtIdAsync(
        string jwtId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(jwtId))
        {
            return Task.FromResult(false);
        }

        lock (_sync)
        {
            var revoked = false;
            var node = _issuanceOrder.First;
            while (node != null)
            {
                var record = node.Value;
                if (string.Equals(record.JwtId, jwtId, StringComparison.Ordinal) &&
                    !record.RevokedAtUtc.HasValue)
                {
                    node.Value = record with
                    {
                        RevokedAtUtc = nowUtc,
                        RevocationReason = reason,
                    };
                    revoked = true;
                }

                node = node.Next;
            }

            return Task.FromResult(revoked);
        }
    }

    public Task<int> RevokeSessionAsync(
        string sessionId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return Task.FromResult(0);
        }

        lock (_sync)
        {
            var count = 0;
            var node = _issuanceOrder.First;
            while (node != null)
            {
                var record = node.Value;
                if (string.Equals(record.SessionId, sessionId, StringComparison.Ordinal) &&
                    !record.RevokedAtUtc.HasValue)
                {
                    node.Value = record with
                    {
                        RevokedAtUtc = nowUtc,
                        RevocationReason = reason,
                    };
                    count++;
                }

                node = node.Next;
            }

            return Task.FromResult(count);
        }
    }

    public Task<int> RevokeAllUserTokensAsync(
        string userId,
        DateTimeOffset nowUtc,
        string reason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Task.FromResult(0);
        }

        lock (_sync)
        {
            var count = 0;
            var node = _issuanceOrder.First;
            while (node != null)
            {
                var record = node.Value;
                if (string.Equals(record.UserId, userId, StringComparison.Ordinal) &&
                    !record.RevokedAtUtc.HasValue)
                {
                    node.Value = record with
                    {
                        RevokedAtUtc = nowUtc,
                        RevocationReason = reason,
                    };
                    count++;
                }

                node = node.Next;
            }

            return Task.FromResult(count);
        }
    }

    public Task<int> PruneExpiredAsync(
        int batchSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (batchSize <= 0)
        {
            return Task.FromResult(0);
        }

        lock (_sync)
        {
            return Task.FromResult(PruneExpiredInternal(_timeProvider.GetUtcNow(), batchSize));
        }
    }

    private void StoreInternal(OpaqueAccessTokenRecord record)
    {
        if (_byHash.TryGetValue(record.TokenHash, out var existing))
        {
            existing.Value = record;
            return;
        }

        if (_byHash.Count >= _capacity && _issuanceOrder.First is { } oldest)
        {
            _issuanceOrder.RemoveFirst();
            _byHash.Remove(oldest.Value.TokenHash);
        }

        var node = _issuanceOrder.AddLast(record);
        _byHash[record.TokenHash] = node;
    }

    private int PruneExpiredInternal(
        DateTimeOffset nowUtc,
        int maxToRemove)
    {
        var removed = 0;
        var current = _issuanceOrder.First;
        while (current != null && removed < maxToRemove)
        {
            var next = current.Next;
            if (current.Value.ExpiresAtUtc <= nowUtc)
            {
                _issuanceOrder.Remove(current);
                _byHash.Remove(current.Value.TokenHash);
                removed++;
            }

            current = next;
        }

        return removed;
    }
}
