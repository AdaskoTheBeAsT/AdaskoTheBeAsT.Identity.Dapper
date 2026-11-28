# User profiles and private folders

Profiles and folders are separate opt-ins. Neither changes the ASP.NET Core Identity user store, adds JWT claims, or registers HTTP routes. The initial persistence implementation is SQLite; the store interfaces do not depend on SQLite.

## Set up SQLite

Use `AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite` and the same database and `IIdentityDbConnectionProvider<SqliteConnection>` as Identity. The connection provider must return a new, unopened connection. Enable `Foreign Keys=True` in the connection string on **all** connections that write to the Identity database, including those that delete users. User deletion then also deletes that user's profile, folders, and shortcuts.

Once `aspnetusers(Id)` exists, apply [the profile migration](../db/SQLite/IdentityUserProfiles.sql), [the folder migration](../db/SQLite/IdentityUserFolders.sql), or both. You can also run `SqliteUserDataSchema.ApplyProfilesAsync` and `ApplyFoldersAsync` with an open connection during deployment. The scripts assume the standard SQLite Identity table name and key representations: `string`, `int`, `long`, or GUID stored as text in `D` format with lowercase letters.

```csharp
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

builder.Services.AddSqliteUserProfiles<Guid, AppProfile>(
    profile => !string.IsNullOrWhiteSpace(profile.DisplayName));

builder.Services.AddSqliteUserFolders<Guid>();
builder.Services.AddScoped<IFolderEntityResolver<Guid>, ProjectFolderResolver>();
```

Resolve the owner from the authenticated local account. Do not accept an owner ID from a request body, route, or query string. The stores trust the supplied owner ID and do not authenticate the caller.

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
