using System;
using System.Security.Cryptography;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;

internal static class JwtKeyMaterialHelper
{
    public static bool IsDemoKey(ReadOnlySpan<byte> keyBytes)
    {
        var hashHex = Convert.ToHexString(SHA256.HashData(keyBytes));
        return string.Equals(hashHex, IdentityJwtOptions.KnownDemoSigningKeySha256Hex, StringComparison.Ordinal);
    }
}
