# User profiles and private folders

Profiles and folders are separate opt-ins. Neither changes the ASP.NET Core Identity user store, adds JWT claims, or registers HTTP routes. Persistence is available across all six ASP.NET Core provider packages (`Sqlite`, `PostgreSql`, `MySql`, `MySqlConnector`, `Oracle`, and `SqlServer`); the store interfaces in `AdaskoTheBeAsT.Identity.Dapper.AspNetCore` are database-agnostic.

## Providers and migrations

Use the `AdaskoTheBeAsT.Identity.Dapper.AspNetCore.<Provider>` package matching your Identity database and the same `IIdentityDbConnectionProvider<TConnection>` as Identity. The connection provider must return a new, unopened connection.

| Provider suffix | Registration methods | Schema helper | Default migrations (`Guid` key) |
| --- | --- | --- | --- |
| `Sqlite` | `AddSqliteUserProfiles`, `AddSqliteUserFolders` | `SqliteUserDataSchema` | [`IdentityUserProfiles.sql`](../db/SQLite/IdentityUserProfiles.sql) · [`IdentityUserFolders.sql`](../db/SQLite/IdentityUserFolders.sql) |
| `PostgreSql` | `AddPostgreSqlUserProfiles`, `AddPostgreSqlUserFolders` | `PostgreSqlUserDataSchema` | [`IdentityUserProfiles.sql`](../db/PostgreSQL/IdentityUserProfiles.sql) · [`IdentityUserFolders.sql`](../db/PostgreSQL/IdentityUserFolders.sql) |
| `MySql` | `AddMySqlUserProfiles`, `AddMySqlUserFolders` | `MySqlUserDataSchema` | [`IdentityUserProfiles.sql`](../db/MySql/IdentityUserProfiles.sql) · [`IdentityUserFolders.sql`](../db/MySql/IdentityUserFolders.sql) |
| `MySqlConnector` | `AddMySqlConnectorUserProfiles`, `AddMySqlConnectorUserFolders` | `MySqlConnectorUserDataSchema` | Uses the same MySQL migrations |
| `Oracle` | `AddOracleUserProfiles`, `AddOracleUserFolders` | `OracleUserDataSchema` | [`IdentityUserProfiles.sql`](../db/Oracle/IdentityUserProfiles.sql) · [`IdentityUserFolders.sql`](../db/Oracle/IdentityUserFolders.sql) |
| `SqlServer` | `AddSqlServerUserProfiles`, `AddSqlServerUserFolders` | `SqlServerUserDataSchema` | [`IdentityUserProfiles.sql`](../db/SqlServer/IdentityUserProfiles.sql) · [`IdentityUserFolders.sql`](../db/SqlServer/IdentityUserFolders.sql) |

Every provider NuGet package also bundles its `IdentityUserProfiles.sql` and `IdentityUserFolders.sql` scripts under `sql/`.

## Set up a provider

Once the Identity user table exists, apply the profile migration, the folder migration, or both. You can also run `<Provider>UserDataSchema.ApplyProfilesAsync<TKey>` and `ApplyFoldersAsync<TKey>` (or pass a `UserDataKeyType` value) with an open connection during deployment, or call `BuildProfilesStatements` / `BuildFoldersStatements` to emit DDL for a custom migration pipeline. Run schema setup from a deployment step or single migration process, not concurrently on each replica.

```csharp
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.PostgreSql.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

builder.Services.AddPostgreSqlUserProfiles<Guid, AppProfile>(
    profile => !string.IsNullOrWhiteSpace(profile.DisplayName));

builder.Services.AddPostgreSqlUserFolders<Guid>();
builder.Services.AddScoped<IFolderEntityResolver<Guid>, ProjectFolderResolver>();
```

All registration methods accept an optional `Action<UserDataStoreOptions>` callback to customize `SchemaName`, `IdentitySchemaName`, `IdentityUsersTableName`, `ProfilesTableName`, `FoldersTableName`, `FolderItemsTableName`, `UserIdColumnType`, and `UserIdConverter`. Pass the same `UserDataStoreOptions` to both schema creation and service registration when overriding defaults.

Resolve the owner from the authenticated local account. Do not accept an owner ID from a request body, route, or query string. The stores trust the supplied owner ID and do not authenticate the caller.

## Database-specific notes

- **User key types (`UserDataKeyType`):** The static SQL scripts under `db/` assume `Guid` user keys (`TEXT` in SQLite, `UUID` in PostgreSQL, `CHAR(36)` in MySQL, `RAW(16)` in Oracle, `UNIQUEIDENTIFIER` in SQL Server). For `string`, `int`, or `long` user keys, generate or apply the schema via `<Provider>UserDataSchema` with `ApplyProfilesAsync<TKey>` / `BuildProfilesStatements(UserDataKeyType.Int32)` (or `String`, `Int64`). If your Identity user table uses a non-default column type (for example `VARCHAR2(450)` instead of Oracle's default `CHAR(36)` for variable-length string keys), set `UserDataStoreOptions.UserIdColumnType` and, if needed, `UserDataStoreOptions.UserIdConverter`.
- **SQLite foreign keys:** Enable `Foreign Keys=True` in the connection string on **all** connections that write to the SQLite database, including those that delete users. User deletion then cascades to that user's profile, folders, and shortcuts.
- **Cascading user deletion with nested folders:** Deleting a user removes their profile, nested folders, and shortcuts automatically on every provider. SQL Server prohibits cascading foreign keys on self-referencing tables, so its `ParentFolderId` foreign key uses `NO ACTION` while `UserId` uses `ON DELETE CASCADE`; deleting a user still removes all of that user's nested folders in one atomic statement. Oracle marks the self-referencing `ParentFolderId` foreign key `DEFERRABLE INITIALLY DEFERRED` so parent-child rows cascade cleanly within the deleting statement.
- **Per-owner write serialization:** Folder mutations and profile saves serialize per owner to preserve optimistic concurrency and prevent folder cycles under concurrent moves (`BEGIN IMMEDIATE` on SQLite; `SELECT ... FOR UPDATE` on the owner's user row on PostgreSQL, MySQL, and Oracle; `WITH (UPDLOCK, ROWLOCK, HOLDLOCK)` on SQL Server).
- **Native JSON storage per database:** `ProfileJson` uses each engine's native JSON column type and validation: SQL Server 2025 `JSON`, PostgreSQL `JSONB` (bound as `NpgsqlDbType.Jsonb`), MySQL 8.4+ / 9.x `JSON`, Oracle 21c+ `JSON` (bound as `OracleDbType.Json`), and SQLite `TEXT CHECK (json_valid(ProfileJson))`.
- **Case-sensitive shortcuts:** `EntityKind` and `EntityKey` comparisons are case-sensitive on every engine (`utf8mb4_bin` on MySQL, `Latin1_General_100_BIN2` on SQL Server, binary default on SQLite, PostgreSQL, and Oracle).

## Typed profiles

Define `AppProfile` as an app-owned model with nested records, objects, and lists. `IUserProfileStore<TKey, TProfile>` stores it as one JSON document. The configured validator runs before each save; serialized documents above 64 KiB are rejected. Keep credentials, roles, and other authorization data in their existing stores.

- `GetAsync` returns `null` if the user has no profile.
- `SaveAsync` with a `null` expected revision creates the profile only if it does not exist. To edit, pass the revision returned by `GetAsync`. A stale revision returns `Conflict`; read again before retrying.
- If the format changes incompatibly, increase `schemaVersion` and register `readOlderProfile` to read older JSON. A read leaves the original row and revision unchanged; the next successful save writes the current version. Deploy readers for the new version before enabling new writes. Older app versions cannot read or overwrite newer profiles.

## Private folders

`IUserFolderStore<TKey>` uses a `null` folder ID to list the virtual root, and a `null` parent ID to create or move a folder to that root. Folder IDs remain stable across renames and moves. A folder may contain child folders and shortcuts. Duplicate folder names are allowed. Moves that create cycles and deletes of non-empty folders return `Conflict`.

Each shortcut stores an `EntityReference(EntityKind, EntityKey)`, not the entity itself. Register one `IFolderEntityResolver<TKey>` for each supported kind. Its `CanReadAsync` checks whether the entity exists and the current owner may read it. The store checks on link and again when listing; unavailable targets and unregistered kinds are not returned. Use consistent, case-sensitive kinds and canonical keys. A shortcut never grants access to its target. Continue to enforce access wherever the app serves the entity itself.

The same target can be linked from multiple folders but only once in each folder. Unlinking is idempotent for an existing folder. `ClearItemsAsync` removes all its shortcuts, including unavailable ones, without touching any child folders or target entities. Unavailable shortcuts still count as items until removed. There is no folder sharing.

For a runnable example, see the [JWT sample's profile and folder API](../samples/JwtSpa/README.md#try-the-profile-and-folder-api).
