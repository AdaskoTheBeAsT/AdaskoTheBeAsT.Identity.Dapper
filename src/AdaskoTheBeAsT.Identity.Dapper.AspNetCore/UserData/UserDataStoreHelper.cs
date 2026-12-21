using System;
using System.Text.RegularExpressions;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public static class UserDataStoreHelper
{
    public static UserDataKeyType ResolveKeyType<TKey>()
        where TKey : notnull
    {
        var type = typeof(TKey);
        if (type == typeof(Guid))
        {
            return UserDataKeyType.Guid;
        }

        if (type == typeof(string))
        {
            return UserDataKeyType.String;
        }

        if (type == typeof(int))
        {
            return UserDataKeyType.Int32;
        }

        if (type == typeof(long))
        {
            return UserDataKeyType.Int64;
        }

        throw new NotSupportedException(
            $"User data key type '{type.FullName}' is not inferred automatically. Use Guid, string, int, or long, or specify a custom UserIdColumnType and UserIdConverter.");
    }

    public static UserDataStoreOptions? BuildOptions(Action<UserDataStoreOptions>? configure)
    {
        if (configure is null)
        {
            return null;
        }

        var options = new UserDataStoreOptions();
        configure(options);
        return options;
    }

    public static object ConvertUserKey<TKey>(TKey key, Func<object, object>? converter)
        where TKey : notnull
    {
        if (converter is not null)
        {
            return converter(key) ?? throw new InvalidOperationException("UserIdConverter returned null.");
        }

        return key;
    }

    public static string? NormalizeColumnType(string? value, Regex pattern, string propertyName)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (value is null)
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 128 || !pattern.IsMatch(trimmed))
        {
            throw new ArgumentException("Invalid SQL column type configured for UserIdColumnType.", propertyName);
        }

        return trimmed;
    }
}
