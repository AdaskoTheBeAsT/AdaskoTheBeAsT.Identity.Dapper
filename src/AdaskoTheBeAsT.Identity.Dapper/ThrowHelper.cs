using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace AdaskoTheBeAsT.Identity.Dapper;

internal static class ThrowHelper
{
    public static void ThrowIfNull(
        [NotNull] object? argument,
        [CallerArgumentExpression(nameof(argument))] string? paramName = null)
    {
#if NETSTANDARD2_0
        if (argument is null)
        {
            ThrowArgumentNull(paramName);
        }
#else
        ArgumentNullException.ThrowIfNull(argument, paramName);
#endif
    }

    public static void ThrowIfNegative(
        int value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
#if NETSTANDARD2_0
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(paramName);
        }
#else
        ArgumentOutOfRangeException.ThrowIfNegative(value, paramName);
#endif
    }

    public static void ThrowIfDisposed(bool condition, object instance)
    {
#if NETSTANDARD2_0
        if (condition)
        {
            throw new ObjectDisposedException(instance.GetType().FullName);
        }
#else
        ObjectDisposedException.ThrowIf(condition, instance);
#endif
    }

#if NETSTANDARD2_0
    [DoesNotReturn]
    private static void ThrowArgumentNull(string? paramName) =>
        throw new ArgumentNullException(paramName);
#endif
}
