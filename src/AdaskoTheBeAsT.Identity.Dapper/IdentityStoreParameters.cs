using System.Collections.Generic;

namespace AdaskoTheBeAsT.Identity.Dapper;

internal static class IdentityStoreParameters
{
    internal const char RecoveryCodeSeparator = ';';
    internal static readonly char[] RecoveryCodeSeparators = [RecoveryCodeSeparator];
    internal static readonly string[] DeleteClaimNames = ["UserId", "ClaimType", "ClaimValue"];

    internal static string JoinRecoveryCodes(IEnumerable<string> recoveryCodes)
    {
#if NETSTANDARD2_0
        return string.Join(";", recoveryCodes);
#else
        return string.Join(RecoveryCodeSeparator, recoveryCodes);
#endif
    }
}
