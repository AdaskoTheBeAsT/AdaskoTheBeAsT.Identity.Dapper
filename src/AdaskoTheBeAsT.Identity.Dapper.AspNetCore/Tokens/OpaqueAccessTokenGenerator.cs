using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using Microsoft.Extensions.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

public sealed class OpaqueAccessTokenGenerator : IJwtTokenGenerator
{
    private readonly IdentityJwtOptions _options;
    private readonly ITokenSecretHasher _secretHasher;
    private readonly IOpaqueAccessTokenStore _opaqueStore;
    private readonly TimeProvider _timeProvider;

    public OpaqueAccessTokenGenerator(
        IOptions<IdentityJwtOptions> options,
        ITokenSecretHasher secretHasher,
        IOpaqueAccessTokenStore opaqueStore,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(secretHasher);
        ArgumentNullException.ThrowIfNull(opaqueStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _options = options.Value;
        _secretHasher = secretHasher;
        _opaqueStore = opaqueStore;
        _timeProvider = timeProvider;
    }

    public async Task<IssuedAccessToken> GenerateAccessTokenAsync(
        JwtTokenDescriptorContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(context.UserId))
        {
            throw new ArgumentException("Context UserId must be non-empty.", nameof(context));
        }

        if (string.IsNullOrWhiteSpace(context.SessionId))
        {
            throw new ArgumentException("Context SessionId must be non-empty.", nameof(context));
        }

        var issuedAtUtc = _timeProvider.GetUtcNow();
        var expiresAtUtc = issuedAtUtc.Add(_options.AccessTokenLifetime);
        var jti = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var rawToken = string.Concat(_options.OpaqueAccessTokenPrefix, _secretHasher.GenerateOpaqueToken());
        var hashed = _secretHasher.HashToken(rawToken);

        var amr = context.AuthenticationMethods.Count > 0
            ? context.AuthenticationMethods.ToArray()
            : ["pwd"];

        var customClaims = context.CustomClaims
            .Where(claim => !JwtTokenGenerator.ReservedClaimTypes.Contains(claim.Type))
            .Select(claim => new OpaqueAccessTokenClaim(claim.Type, claim.Value, claim.ValueType))
            .ToArray();

        var record = new OpaqueAccessTokenRecord(
            Guid.NewGuid(),
            hashed.HashHex,
            hashed.KeyId,
            jti,
            context.SessionId,
            context.UserId,
            _options.Issuer,
            _options.Audiences.ToArray(),
            amr,
            customClaims,
            issuedAtUtc,
            expiresAtUtc);

        await _opaqueStore.StoreAsync(record, cancellationToken).ConfigureAwait(false);

        var expiresInSeconds = (int)Math.Max(1, Math.Round(_options.AccessTokenLifetime.TotalSeconds, MidpointRounding.ToEven));
        return new IssuedAccessToken(
            rawToken,
            jti,
            context.SessionId,
            issuedAtUtc,
            expiresAtUtc,
            expiresInSeconds);
    }
}
