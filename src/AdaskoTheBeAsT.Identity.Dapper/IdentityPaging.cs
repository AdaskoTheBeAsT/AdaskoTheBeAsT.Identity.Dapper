using System;

namespace AdaskoTheBeAsT.Identity.Dapper;

public static class IdentityPaging
{
    public const int MaxPageSize = 1000;

    internal static void Validate(int offset, int pageSize)
    {
        ThrowHelper.ThrowIfNegative(offset);

        if (pageSize < 1 || pageSize > MaxPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        }
    }
}
