using System;
using System.Text.RegularExpressions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Internal;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.UserData;

internal sealed partial class SqlServerUserDataConfig
{
    private const int MaxSchemaLength = 63;
    private const int MaxTableLength = 48;

    private SqlServerUserDataConfig(UserDataStoreOptions? options)
    {
        SchemaName = ResolveIdentifier(
            options?.SchemaName,
            "dbo",
            MaxSchemaLength,
            nameof(UserDataStoreOptions.SchemaName));
        IdentitySchemaName = options?.IdentitySchemaName is null
            ? SchemaName
            : ResolveIdentifier(
                options.IdentitySchemaName,
                SchemaName,
                MaxSchemaLength,
                nameof(UserDataStoreOptions.IdentitySchemaName));
        IdentityUsersTableName = ResolveIdentifier(
            options?.IdentityUsersTableName,
            "AspNetUsers",
            MaxTableLength,
            nameof(UserDataStoreOptions.IdentityUsersTableName));
        ProfilesTableName = ResolveIdentifier(
            options?.ProfilesTableName,
            "IdentityUserProfiles",
            MaxTableLength,
            nameof(UserDataStoreOptions.ProfilesTableName));
        FoldersTableName = ResolveIdentifier(
            options?.FoldersTableName,
            "IdentityUserFolders",
            MaxTableLength,
            nameof(UserDataStoreOptions.FoldersTableName));
        FolderItemsTableName = ResolveIdentifier(
            options?.FolderItemsTableName,
            "IdentityFolderItems",
            MaxTableLength,
            nameof(UserDataStoreOptions.FolderItemsTableName));
        UserIdColumnType = UserDataStoreHelper.NormalizeColumnType(
            options?.UserIdColumnType,
            ColumnTypePattern,
            nameof(UserDataStoreOptions.UserIdColumnType));
        UserIdConverter = options?.UserIdConverter;
        UsersTable = SqlIdentifierValidator.QuoteQualifiedTable(IdentitySchemaName, IdentityUsersTableName);
        ProfilesTable = SqlIdentifierValidator.QuoteQualifiedTable(SchemaName, ProfilesTableName);
        FoldersTable = SqlIdentifierValidator.QuoteQualifiedTable(SchemaName, FoldersTableName);
        FolderItemsTable = SqlIdentifierValidator.QuoteQualifiedTable(SchemaName, FolderItemsTableName);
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

    public static SqlServerUserDataConfig Create(UserDataStoreOptions? options) =>
        new(options);

    public object ConvertUserKey<TKey>(TKey key)
        where TKey : notnull =>
        UserDataStoreHelper.ConvertUserKey(key, UserIdConverter);

    public string ResolveUserIdColumnType(UserDataKeyType keyType)
    {
        return UserIdColumnType ?? keyType switch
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
}
