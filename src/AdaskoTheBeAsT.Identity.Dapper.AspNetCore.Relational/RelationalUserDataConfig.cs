using System.Text.RegularExpressions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;

internal sealed partial class RelationalUserDataConfig
{
    private const int MaxSchemaLength = 63;
    private const int MaxTableLength = 48;

    private RelationalUserDataConfig(
        SqlDialect dialect,
        string? schemaName,
        string? identitySchemaName,
        string identityUsersTableName,
        string profilesTableName,
        string foldersTableName,
        string folderItemsTableName,
        string? userIdColumnType,
        Func<object, object>? userIdConverter)
    {
        Dialect = dialect;
        SchemaName = schemaName;
        IdentitySchemaName = identitySchemaName;
        IdentityUsersTableName = identityUsersTableName;
        ProfilesTableName = profilesTableName;
        FoldersTableName = foldersTableName;
        FolderItemsTableName = folderItemsTableName;
        UserIdColumnType = userIdColumnType;
        UserIdConverter = userIdConverter;
        UsersTable = FormatTable(dialect, identitySchemaName, identityUsersTableName);
        ProfilesTable = FormatTable(dialect, schemaName, profilesTableName);
        FoldersTable = FormatTable(dialect, schemaName, foldersTableName);
        FolderItemsTable = FormatTable(dialect, schemaName, folderItemsTableName);
    }

    public SqlDialect Dialect { get; }

    public string? SchemaName { get; }

    public string? IdentitySchemaName { get; }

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

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IdentifierPattern { get; }

    [GeneratedRegex(
        @"\A[A-Za-z][A-Za-z0-9_]*(\(\d+(\s*,\s*\d+|\s+(CHAR|BYTE))?\))?(\s+CHARACTER\s+SET\s+[A-Za-z0-9_]+)?(\s+COLLATE\s+[A-Za-z0-9_]+)?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex ColumnTypePattern { get; }

    public static RelationalUserDataConfig Create(SqlDialect dialect, UserDataStoreOptions? options)
    {
        ArgumentNullException.ThrowIfNull(dialect);

        var defaultSchema = dialect.IsPostgreSql ? "public" : null;
        var schemaName = options?.SchemaName is null
            ? defaultSchema
            : NormalizeOptionalSchema(options.SchemaName, nameof(UserDataStoreOptions.SchemaName));
        var identitySchemaName = options?.IdentitySchemaName is null
            ? schemaName
            : NormalizeOptionalSchema(options.IdentitySchemaName, nameof(UserDataStoreOptions.IdentitySchemaName));

        var identityUsersTable = ResolveTableName(
            options?.IdentityUsersTableName,
            dialect.IsOracle ? "ASPNETUSERS" : "aspnetusers",
            nameof(UserDataStoreOptions.IdentityUsersTableName));
        var profilesTable = ResolveTableName(
            options?.ProfilesTableName,
            dialect.IsOracle ? "IDENTITY_USER_PROFILES" : "identity_user_profiles",
            nameof(UserDataStoreOptions.ProfilesTableName));
        var foldersTable = ResolveTableName(
            options?.FoldersTableName,
            dialect.IsOracle ? "IDENTITY_USER_FOLDERS" : "identity_user_folders",
            nameof(UserDataStoreOptions.FoldersTableName));
        var folderItemsTable = ResolveTableName(
            options?.FolderItemsTableName,
            dialect.IsOracle ? "IDENTITY_FOLDER_ITEMS" : "identity_folder_items",
            nameof(UserDataStoreOptions.FolderItemsTableName));

        var columnType = NormalizeOptionalColumnType(options?.UserIdColumnType, nameof(UserDataStoreOptions.UserIdColumnType));
        return new RelationalUserDataConfig(
            dialect,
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

        if (key is Guid guid)
        {
            if (Dialect.IsOracle)
            {
                return guid.ToByteArray();
            }

            if (Dialect.IsSqlite || Dialect.IsMySql)
            {
                return guid.ToString("D");
            }

            return guid;
        }

        return key;
    }

    public string? ResolveUserIdColumnType(UserDataKeyType keyType)
    {
        if (UserIdColumnType is not null)
        {
            return UserIdColumnType;
        }

        if (Dialect.IsSqlite)
        {
            return null;
        }

        if (Dialect.IsPostgreSql)
        {
            return keyType switch
            {
                UserDataKeyType.Guid => "UUID",
                UserDataKeyType.String => "VARCHAR(450)",
                UserDataKeyType.Int32 => "INTEGER",
                UserDataKeyType.Int64 => "BIGINT",
                _ => throw new ArgumentOutOfRangeException(nameof(keyType), keyType, "Unsupported user data key type."),
            };
        }

        if (Dialect.IsMySql)
        {
            return keyType switch
            {
                UserDataKeyType.Guid => "CHAR(36)",
                UserDataKeyType.String => "CHAR(36)",
                UserDataKeyType.Int32 => "INT",
                UserDataKeyType.Int64 => "BIGINT",
                _ => throw new ArgumentOutOfRangeException(nameof(keyType), keyType, "Unsupported user data key type."),
            };
        }

        if (Dialect.IsOracle)
        {
            return keyType switch
            {
                UserDataKeyType.Guid => "RAW(16)",
                UserDataKeyType.String => "CHAR(36)",
                UserDataKeyType.Int32 => "INTEGER",
                UserDataKeyType.Int64 => "NUMBER(19)",
                _ => throw new ArgumentOutOfRangeException(nameof(keyType), keyType, "Unsupported user data key type."),
            };
        }

        throw new NotSupportedException("Unsupported SQL engine.");
    }

    private static string FormatTable(SqlDialect dialect, string? schema, string name) =>
        dialect.IsSqlite && string.IsNullOrEmpty(schema)
            ? name
            : dialect.Table(schema, name);

    private static string? NormalizeOptionalSchema(string value, string propertyName)
    {
        if (value.Length == 0)
        {
            return null;
        }

        if (value.Length > MaxSchemaLength || !IdentifierPattern.IsMatch(value))
        {
            throw new ArgumentException($"Invalid SQL identifier configured for {propertyName}.", propertyName);
        }

        return value;
    }

    private static string ResolveTableName(string? configured, string fallback, string propertyName)
    {
        if (configured is null)
        {
            return fallback;
        }

        if (configured.Length == 0 || configured.Length > MaxTableLength || !IdentifierPattern.IsMatch(configured))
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
