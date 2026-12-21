using System;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public sealed class UserDataStoreOptions
{
    public string? SchemaName { get; set; }

    public string? IdentitySchemaName { get; set; }

    public string? IdentityUsersTableName { get; set; }

    public string? ProfilesTableName { get; set; }

    public string? FoldersTableName { get; set; }

    public string? FolderItemsTableName { get; set; }

    public string? UserIdColumnType { get; set; }

    public Func<object, object>? UserIdConverter { get; set; }
}
