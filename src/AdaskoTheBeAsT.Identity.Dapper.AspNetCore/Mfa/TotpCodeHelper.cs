using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using OtpNet;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Mfa;

internal static class TotpCodeHelper
{
    private const int Digits = 6;
    private const int PeriodSeconds = 30;

    public static string GenerateSecretBase32(TotpHashAlgorithm algorithm = TotpHashAlgorithm.Sha1)
    {
        var (byteLength, _, _) = ResolveAlgorithmSpec(algorithm);
        var bytes = RandomNumberGenerator.GetBytes(byteLength);
        try
        {
            return Base32Encoding.ToString(bytes).TrimEnd('=');
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public static string FormatKeyForManualEntry(string unformattedKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unformattedKey);
        var sb = new StringBuilder(unformattedKey.Length + (unformattedKey.Length / 4));
        var currentPosition = 0;
        while (currentPosition + 4 < unformattedKey.Length)
        {
            sb.Append(unformattedKey.AsSpan(currentPosition, 4));
            sb.Append(' ');
            currentPosition += 4;
        }

        if (currentPosition < unformattedKey.Length)
        {
            sb.Append(unformattedKey.AsSpan(currentPosition));
        }

        return sb.ToString().ToLowerInvariant();
    }

    public static string BuildOtpAuthUri(
        string issuer,
        string accountName,
        string unformattedBase32Secret,
        TotpHashAlgorithm algorithm = TotpHashAlgorithm.Sha1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);
        ArgumentException.ThrowIfNullOrWhiteSpace(unformattedBase32Secret);

        var (_, algorithmQuery, _) = ResolveAlgorithmSpec(algorithm);
        var escapedIssuer = Uri.EscapeDataString(issuer);
        var escapedAccount = Uri.EscapeDataString(accountName);
        var escapedSecret = Uri.EscapeDataString(unformattedBase32Secret);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"otpauth://totp/{escapedIssuer}:{escapedAccount}?secret={escapedSecret}&issuer={escapedIssuer}{algorithmQuery}&digits={Digits}&period={PeriodSeconds}");
    }

    public static bool TryValidateCode(
        string base32Secret,
        string candidateCode,
        DateTimeOffset nowUtc,
        out long matchedTimeStep,
        TotpHashAlgorithm algorithm = TotpHashAlgorithm.Sha1)
    {
        matchedTimeStep = 0;
        var (_, _, hashMode) = ResolveAlgorithmSpec(algorithm);
        var normalizedCode = NormalizeCode(candidateCode);
        if (normalizedCode.Length != Digits || !int.TryParse(normalizedCode, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        var normalizedKey = NormalizeCode(base32Secret.Trim()).TrimEnd('=');
        if (normalizedKey.Length < 2 || nowUtc < DateTimeOffset.UnixEpoch)
        {
            return false;
        }

        byte[] keyBytes;
        try
        {
            keyBytes = Base32Encoding.ToBytes(normalizedKey);
        }
        catch (ArgumentException)
        {
            return false;
        }

        try
        {
            return TryMatchTimeStep(keyBytes, normalizedCode, nowUtc, hashMode, out matchedTimeStep);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    public static string NormalizeCode(string? rawCode)
    {
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(rawCode.Length);
        foreach (var ch in rawCode)
        {
            if (ch is ' ' or '-')
            {
                continue;
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    private static (int SecretByteLength, string UriAlgorithmQuery, OtpHashMode HashMode) ResolveAlgorithmSpec(
        TotpHashAlgorithm algorithm) =>
        algorithm switch
        {
            TotpHashAlgorithm.Sha1 => (20, string.Empty, OtpHashMode.Sha1),
            TotpHashAlgorithm.Sha256 => (32, "&algorithm=SHA256", OtpHashMode.Sha256),
            TotpHashAlgorithm.Sha512 => (64, "&algorithm=SHA512", OtpHashMode.Sha512),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unsupported TOTP hash algorithm."),
        };

    private static bool TryMatchTimeStep(
        byte[] keyBytes,
        string normalizedCode,
        DateTimeOffset nowUtc,
        OtpHashMode hashMode,
        out long matchedTimeStep)
    {
        var totp = new Totp(keyBytes, PeriodSeconds, hashMode, Digits);
        var currentStep = nowUtc.ToUnixTimeSeconds() / PeriodSeconds;
        Span<byte> candidate = stackalloc byte[Digits];
        Span<byte> expected = stackalloc byte[Digits];
        _ = Encoding.ASCII.GetBytes(normalizedCode, candidate);

        // Keep oldest-first matching so existing replay markers still identify the same step.
        for (var step = Math.Max(0, currentStep - 1); step <= currentStep + 1; step++)
        {
            var timestamp = step * PeriodSeconds;
            if (timestamp > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            {
                break;
            }

            var code = totp.ComputeTotp(DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime);
            _ = Encoding.ASCII.GetBytes(code, expected);
            if (CryptographicOperations.FixedTimeEquals(expected, candidate))
            {
                matchedTimeStep = step;
                return true;
            }
        }

        matchedTimeStep = 0;
        return false;
    }
}
