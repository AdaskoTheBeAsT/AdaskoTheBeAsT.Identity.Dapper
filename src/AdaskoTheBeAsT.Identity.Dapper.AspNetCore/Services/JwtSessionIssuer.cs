using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Claims;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Models;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Refresh;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Revocation;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Services;

internal sealed class JwtSessionIssuer<TUser>
    where TUser : class
{
    private readonly UserManager<TUser> _userManager;
    private readonly IJwtClaimsProvider<TUser> _claimsProvider;
    private readonly IJwtTokenGenerator _tokenGenerator;
    private readonly ITokenSecretHasher _secretHasher;
    private readonly IRefreshTokenStore _refreshTokenStore;
    private readonly ITokenRevocationStore _revocationStore;
    private readonly IOpaqueAccessTokenStore _opaqueAccessTokenStore;
    private readonly TimeProvider _timeProvider;
    private readonly IOptionsMonitor<IdentityJwtOptions> _optionsMonitor;

    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "Session issuance and revocation share independently configurable token providers and stores resolved by DI.")]
    public JwtSessionIssuer(
        UserManager<TUser> userManager,
        IJwtClaimsProvider<TUser> claimsProvider,
        IJwtTokenGenerator tokenGenerator,
        ITokenSecretHasher secretHasher,
        IRefreshTokenStore refreshTokenStore,
        ITokenRevocationStore revocationStore,
        IOpaqueAccessTokenStore opaqueAccessTokenStore,
        TimeProvider timeProvider,
        IOptionsMonitor<IdentityJwtOptions> optionsMonitor)
    {
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(claimsProvider);
        ArgumentNullException.ThrowIfNull(tokenGenerator);
        ArgumentNullException.ThrowIfNull(secretHasher);
        ArgumentNullException.ThrowIfNull(refreshTokenStore);
        ArgumentNullException.ThrowIfNull(revocationStore);
        ArgumentNullException.ThrowIfNull(opaqueAccessTokenStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(optionsMonitor);

        _userManager = userManager;
        _claimsProvider = claimsProvider;
        _tokenGenerator = tokenGenerator;
        _secretHasher = secretHasher;
        _refreshTokenStore = refreshTokenStore;
        _revocationStore = revocationStore;
        _opaqueAccessTokenStore = opaqueAccessTokenStore;
        _timeProvider = timeProvider;
        _optionsMonitor = optionsMonitor;
    }

    public async Task<JwtLoginResponse> IssueNewSessionAsync(
        TUser user,
        IReadOnlyList<string> authenticationMethods,
        CancellationToken cancellationToken)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var options = _optionsMonitor.CurrentValue;
        var userId = await _userManager.GetUserIdAsync(user).ConfigureAwait(false);
        var securityStamp = _userManager.SupportsUserSecurityStamp
            ? await _userManager.GetSecurityStampAsync(user).ConfigureAwait(false)
            : null;

        var sessionId = Guid.NewGuid().ToString("N");
        var customClaims = await _claimsProvider.GetClaimsAsync(user, cancellationToken).ConfigureAwait(false);
        var accessToken = await _tokenGenerator
            .GenerateAccessTokenAsync(
                new JwtTokenDescriptorContext(userId, sessionId, authenticationMethods, customClaims),
                cancellationToken)
            .ConfigureAwait(false);

        var sessionExpiresAtUtc = nowUtc + options.AbsoluteSessionLifetime;
        var refreshExpiresAtUtc = nowUtc + options.RefreshTokenLifetime;
        if (refreshExpiresAtUtc > sessionExpiresAtUtc)
        {
            refreshExpiresAtUtc = sessionExpiresAtUtc;
        }

        var rawRefreshToken = _secretHasher.GenerateOpaqueToken();
        var hashedRefresh = _secretHasher.HashToken(rawRefreshToken);

        var refreshRecord = new RefreshTokenRecord(
            Guid.NewGuid(),
            hashedRefresh.HashHex,
            hashedRefresh.KeyId,
            sessionId,
            userId,
            securityStamp,
            string.Join(',', authenticationMethods),
            nowUtc,
            refreshExpiresAtUtc,
            sessionExpiresAtUtc,
            ConsumedAtUtc: null,
            ReplacedByTokenHash: null,
            RevokedAtUtc: null,
            RevocationReason: null);

        await _refreshTokenStore.StoreAsync(refreshRecord, cancellationToken).ConfigureAwait(false);

        return new JwtLoginResponse
        {
            TwoFactorRequired = false,
            MfaEnrollmentRequired = false,
            TokenType = "Bearer",
            AccessToken = accessToken.AccessToken,
            ExpiresIn = accessToken.ExpiresInSeconds,
            RefreshToken = rawRefreshToken,
            SessionId = sessionId,
        };
    }

    public async Task RevokeAllUserSessionsAsync(
        string userId,
        string? extraSessionId,
        string? extraJwtId,
        string reason,
        CancellationToken cancellationToken)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var options = _optionsMonitor.CurrentValue;
        var retentionExpiryUtc = nowUtc + options.AccessTokenLifetime + options.ClockSkew;

        var sessionIds = await _refreshTokenStore
            .RevokeAllUserSessionsAsync(userId, nowUtc, reason, cancellationToken)
            .ConfigureAwait(false);

        await _opaqueAccessTokenStore
            .RevokeAllUserTokensAsync(userId, nowUtc, reason, cancellationToken)
            .ConfigureAwait(false);

        var uniqueSessions = new HashSet<string>(sessionIds, StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(extraSessionId))
        {
            await _refreshTokenStore
                .RevokeSessionAsync(extraSessionId, nowUtc, reason, cancellationToken)
                .ConfigureAwait(false);
            await _opaqueAccessTokenStore
                .RevokeSessionAsync(extraSessionId, nowUtc, reason, cancellationToken)
                .ConfigureAwait(false);
            uniqueSessions.Add(extraSessionId);
        }

        foreach (var sid in uniqueSessions)
        {
            await _revocationStore.RevokeAsync(
                    new TokenRevocationEntry(
                        options.Issuer,
                        RevocationSubjectType.SessionId,
                        sid,
                        nowUtc,
                        retentionExpiryUtc,
                        RevokedBeforeUtc: null,
                        reason),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await RevokeJtiAndUserCutoffAsync(userId, extraJwtId, nowUtc, retentionExpiryUtc, options.Issuer, reason, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task RevokeJtiAndUserCutoffAsync(
        string userId,
        string? extraJwtId,
        DateTimeOffset nowUtc,
        DateTimeOffset retentionExpiryUtc,
        string issuer,
        string reason,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(extraJwtId))
        {
            await _opaqueAccessTokenStore
                .RevokeByJwtIdAsync(extraJwtId, nowUtc, reason, cancellationToken)
                .ConfigureAwait(false);
            await _revocationStore.RevokeAsync(
                    new TokenRevocationEntry(
                        issuer,
                        RevocationSubjectType.Jti,
                        extraJwtId,
                        nowUtc,
                        retentionExpiryUtc,
                        RevokedBeforeUtc: null,
                        reason),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var priorSecondCutoffUtc = DateTimeOffset.FromUnixTimeSeconds(nowUtc.ToUnixTimeSeconds() - 1);
        await _revocationStore.RevokeAsync(
                new TokenRevocationEntry(
                    issuer,
                    RevocationSubjectType.UserId,
                    userId,
                    nowUtc,
                    retentionExpiryUtc,
                    priorSecondCutoffUtc,
                    reason),
                cancellationToken)
            .ConfigureAwait(false);
    }
}
