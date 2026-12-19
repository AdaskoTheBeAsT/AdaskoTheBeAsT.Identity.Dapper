using System;
using System.Text.RegularExpressions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Internal;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.UserData;

internal sealed partial class SqlServerUserDataConfig
{
    private const int MaxSchemaLength = 63;
    private const int MaxTableLength = 48;

    private SqlServerUserDataConfig(
        string schemaName,
        string identitySchemaName,
        string identityUsersTableName,
        string profilesTableName,
        string foldersTableName,
        string folderItemsTableName,
        string? userIdColumnType,
        Func<object, object>? userIdConverter)
    {
        SchemaName = schemaName;
        IdentitySchemaName = identitySchemaName;
        IdentityUsersTableName = identityUsersTableName;
        ProfilesTableName = profilesTableName;
        FoldersTableName = foldersTableName;
        FolderItemsTableName = folderItemsTableName;
        UserIdColumnType = userIdColumnType;
        UserIdConverter = userIdConverter;
        UsersTable = SqlIdentifierValidator.QuoteQualifiedTable(identitySchemaName, identityUsersTableName);
        ProfilesTable = SqlIdentifierValidator.QuoteQualifiedTable(schemaName, profilesTableName);
        FoldersTable = SqlIdentifierValidator.QuoteQualifiedTable(schemaName, foldersTableName);
        FolderItemsTable = SqlIdentifierValidator.QuoteQualifiedTable(schemaName, folderItemsTableName);
    }

    public string SchemaName { get; }

    public string IdentitySchemaName { get; }

    public string IdentityUsersTableName { get; }

    public string ProfilesTableName { get; }

    public string FoldersTableName { get; }

    public string FolderItemsTableName { get; }

    public string? UserIdColumnType { get; }

    public Func<object, object>? UserIdConverter { get; }

    public string UsersTable { get; }

    public string ProfilesTable { get; }

    public string FoldersTable { get; }

    public string FolderItemsTable { get; }

    [GeneratedRegex(
        @"\A[A-Za-z][A-Za-z0-9_]*(\(\d+(\s*,\s*\d+)?\))?(\s+COLLATE\s+[A-Za-z0-9_]+)?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex ColumnTypePattern { get; }

    public static SqlServerUserDataConfig Create(UserDataStoreOptions? options)
    {
        var schemaName = ResolveIdentifier(
            options?.SchemaName,
            "dbo",
            MaxSchemaLength,
            nameof(UserDataStoreOptions.SchemaName));
        var identitySchemaName = options?.IdentitySchemaName is null
            ? schemaName
            : ResolveIdentifier(
                options.IdentitySchemaName,
                schemaName,
                MaxSchemaLength,
                nameof(UserDataStoreOptions.IdentitySchemaName));
        var identityUsersTable = ResolveIdentifier(
            options?.IdentityUsersTableName,
            "AspNetUsers",
            MaxTableLength,
            nameof(UserDataStoreOptions.IdentityUsersTableName));
        var profilesTable = ResolveIdentifier(
            options?.ProfilesTableName,
            "IdentityUserProfiles",
            MaxTableLength,
            nameof(UserDataStoreOptions.ProfilesTableName));
        var foldersTable = ResolveIdentifier(
            options?.FoldersTableName,
            "IdentityUserFolders",
            MaxTableLength,
            nameof(UserDataStoreOptions.FoldersTableName));
        var folderItemsTable = ResolveIdentifier(
            options?.FolderItemsTableName,
            "IdentityFolderItems",
            MaxTableLength,
            nameof(UserDataStoreOptions.FolderItemsTableName));
        var columnType = NormalizeOptionalColumnType(options?.UserIdColumnType, nameof(UserDataStoreOptions.UserIdColumnType));

        return new SqlServerUserDataConfig(
            schemaName,
            identitySchemaName,
            identityUsersTable,
            profilesTable,
            foldersTable,
            folderItemsTable,
            columnType,
            options?.UserIdConverter);
    }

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

    public object ConvertUserKey<TKey>(TKey key)
        where TKey : notnull
    {
        if (UserIdConverter is not null)
        {
            return UserIdConverter(key) ?? throw new InvalidOperationException("UserIdConverter returned null.");
        }

        return key;
    }

    public string ResolveUserIdColumnType(UserDataKeyType keyType)
    {
        if (UserIdColumnType is not null)
        {
            return UserIdColumnType;
        }

        return keyType switch
        {
            UserDataKeyType.Guid => "UNIQUEIDENTIFIER",
            UserDataKeyType.String => "NVARCHAR(450)",
            UserDataKeyType.Int32 => "INT",
            UserDataKeyType.Int64 => "BIGINT",
            _ => throw new ArgumentOutOfRangeException(nameof(keyType), keyType, "Unsupported user data key type."),
        };
    }

    private static string ResolveIdentifier(string? configured, string fallback, int maxLength, string propertyName)
    {
        if (configured is null)
        {
            return fallback;
        }

        if (configured.Length == 0 || configured.Length > maxLength || !SqlIdentifierValidator.IsValid(configured))
        {
            throw new ArgumentException($"Invalid SQL identifier configured for {propertyName}.", propertyName);
        }

        return configured;
    }

    private static string? NormalizeOptionalColumnType(string? value, string propertyName)
    {
        if (value is null)
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 128 || !ColumnTypePattern.IsMatch(trimmed))
        {
            throw new ArgumentException("Invalid SQL column type configured for UserIdColumnType.", propertyName);
        }

        return trimmed;
    }
}
