using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Mfa;

public interface IMfaChallengeStore
{
    Task StoreAsync(
        MfaChallengeRecord record,
        CancellationToken cancellationToken);

    Task<MfaChallengeRecord?> FindAsync(
        string tokenHash,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    Task<MfaChallengeAttemptResult> IncrementAttemptAsync(
        string tokenHash,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    Task<bool> ConsumeAsync(
        string tokenHash,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Rotates the OTP atomically only if the challenge is unexpired, the cooldown
    /// has ended, and <paramref name="resendCount"/> is exactly one above the stored count.
    /// </summary>
    /// <param name="tokenHash">Hash identifying the challenge.</param>
    /// <param name="selectedMethod">MFA delivery method for the new code.</param>
    /// <param name="otpCodeHash">Hash of the new OTP.</param>
    /// <param name="hashKeyId">Identifier of the key that hashed the OTP.</param>
    /// <param name="resendCount">Expected resend count after the update.</param>
    /// <param name="resendAvailableAtUtc">Earliest time another resend is allowed.</param>
    /// <param name="nowUtc">Time used to check expiry and cooldown.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "Preserve the public contract implemented by custom MFA stores.")]
    Task<bool> UpdateOtpStateAsync(
        string tokenHash,
        string selectedMethod,
        string otpCodeHash,
        string hashKeyId,
        int resendCount,
        DateTimeOffset resendAvailableAtUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    Task<bool> TryRecordUsedOtpAsync(
        string replayTokenHash,
        string hashKeyId,
        string userId,
        DateTimeOffset nowUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken);

    Task<int> PruneExpiredAsync(
        int batchSize,
        CancellationToken cancellationToken);
}
