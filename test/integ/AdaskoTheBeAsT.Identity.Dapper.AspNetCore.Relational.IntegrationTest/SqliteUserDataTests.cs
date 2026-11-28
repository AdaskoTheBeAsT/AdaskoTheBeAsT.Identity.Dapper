using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational.IntegrationTest;

public sealed class SqliteUserDataTests
{
    [Fact]
    public async Task ProfilesRoundTripNestedDataAndRejectConcurrentAndStaleWrites()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        using var services = database.BuildServices();
        using var scope = services.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var initial = new TestProfile("Ada", new ProfilePreferences("en-GB", true));

        Assert.Null(await profiles.GetAsync(database.Ada, ct));
        Assert.Equal(UserDataStatus.InvalidInput, (await profiles.SaveAsync(database.Ada, initial with { Name = " " }, null, ct)).Status);
        Assert.Equal(UserDataStatus.InvalidInput, (await profiles.SaveAsync(database.Ada, initial with { Name = new string('x', 65536) }, null, ct)).Status);
        var creates = await Task.WhenAll(
            Task.Run(() => profiles.SaveAsync(database.Ada, initial, null, ct), ct),
            Task.Run(() => profiles.SaveAsync(database.Ada, initial, null, ct), ct));

        var created = Assert.Single(creates, r => r.Status == UserDataStatus.Success);
        Assert.Single(creates, r => r.Status == UserDataStatus.Conflict);
        var saved = Assert.IsType<UserProfile<TestProfile>>(created.Profile);
        Assert.Equal(saved, await profiles.GetAsync(database.Ada, ct));
        Assert.Equal(initial, saved.Profile);
        Assert.Null(await profiles.GetAsync(database.Grace, ct));
        Assert.Equal(UserDataStatus.Conflict, (await profiles.SaveAsync(database.Grace, initial, saved.Revision, ct)).Status);

        var updates = await Task.WhenAll(
            Task.Run(() => profiles.SaveAsync(database.Ada, initial with { Name = "first" }, saved.Revision, ct), ct),
            Task.Run(() => profiles.SaveAsync(database.Ada, initial with { Name = "second" }, saved.Revision, ct), ct));
        var updated = Assert.Single(updates, r => r.Status == UserDataStatus.Success);
        Assert.Single(updates, r => r.Status == UserDataStatus.Conflict);
        Assert.NotEqual(saved.Revision, updated.Profile?.Revision);
        Assert.Equal(updated.Profile, await profiles.GetAsync(database.Ada, ct));
    }

    [Fact]
    public async Task ProfileEvolutionReadsOlderJsonAndPreventsDowngradingIt()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        using var oldServices = database.BuildServices();
        using var oldScope = oldServices.CreateScope();
        var oldStore = oldScope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var original = new TestProfile("Ada", new ProfilePreferences("en-GB", true));
        var oldProfile = Assert.IsType<UserProfile<TestProfile>>((await oldStore.SaveAsync(database.Ada, original, null, ct)).Profile);

        using var newServices = database.BuildServices(
            schemaVersion: 2,
            readOlderProfile: static (version, json) =>
            {
                Assert.Equal(1, version);
                return new TestProfile(json.GetProperty("Name").GetString()!, new ProfilePreferences("fr-FR", false));
            });
        using var newScope = newServices.CreateScope();
        var newStore = newScope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var read = Assert.IsType<UserProfile<TestProfile>>(await newStore.GetAsync(database.Ada, ct));
        Assert.Equal(oldProfile.Revision, read.Revision);
        Assert.Equal(1, read.SchemaVersion);
        Assert.Equal("fr-FR", read.Profile.Preferences.Locale);

        var upgraded = Assert.IsType<UserProfile<TestProfile>>((await newStore.SaveAsync(database.Ada, read.Profile, read.Revision, ct)).Profile);
        Assert.Equal(2, upgraded.SchemaVersion);
        Assert.Equal(upgraded, await newStore.GetAsync(database.Ada, ct));
        Assert.Equal(UserDataStatus.Conflict, (await oldStore.SaveAsync(database.Ada, original, upgraded.Revision, ct)).Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => oldStore.GetAsync(database.Ada, ct));
    }

    [Fact]
    public async Task FolderMovesAreOwnerScopedAndRejectConcurrentCycles()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        using var services = database.BuildServices();
        using var scope = services.CreateScope();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();
        var ada = database.Ada;
        var grace = database.Grace;
        var rootA = Assert.IsType<Guid>((await folders.CreateAsync(ada, null, "A", ct)).FolderId);
        var rootB = Assert.IsType<Guid>((await folders.CreateAsync(ada, null, "B", ct)).FolderId);
        var foreign = Assert.IsType<Guid>((await folders.CreateAsync(grace, null, "Grace", ct)).FolderId);
        var child = Assert.IsType<Guid>((await folders.CreateAsync(ada, rootA, "child", ct)).FolderId);
        var grandchild = Assert.IsType<Guid>((await folders.CreateAsync(ada, child, "grandchild", ct)).FolderId);

        Assert.Null(await folders.ListAsync(grace, rootA, ct));
        Assert.Equal(UserDataStatus.NotFound, (await folders.CreateAsync(ada, foreign, "foreign child", ct)).Status);
        Assert.Equal(UserDataStatus.NotFound, await folders.MoveAsync(ada, rootA, foreign, ct));
        Assert.Equal(UserDataStatus.NotFound, await folders.RenameAsync(grace, rootA, "foreign edit", ct));
        Assert.Equal(UserDataStatus.NotFound, await folders.DeleteAsync(grace, rootA, ct));
        Assert.Equal(UserDataStatus.InvalidInput, await folders.RenameAsync(ada, rootA, " ", ct));
        Assert.Equal(UserDataStatus.Success, await folders.RenameAsync(ada, rootA, " Renamed ", ct));
        Assert.Equal("Renamed", (await folders.ListAsync(ada, rootA, ct))?.Folder?.Name);
        Assert.Equal(UserDataStatus.Conflict, await folders.MoveAsync(ada, rootA, rootA, ct));
        Assert.Equal(UserDataStatus.Conflict, await folders.MoveAsync(ada, rootA, grandchild, ct));
        Assert.Equal(UserDataStatus.Conflict, await folders.DeleteAsync(ada, rootA, ct));

        var moves = await Task.WhenAll(
            Task.Run(() => folders.MoveAsync(ada, rootA, rootB, ct), ct),
            Task.Run(() => folders.MoveAsync(ada, rootB, rootA, ct), ct));
        Assert.Single(moves, status => status == UserDataStatus.Success);
        Assert.Single(moves, status => status == UserDataStatus.Conflict);
        var root = Assert.IsType<FolderContents>(await folders.ListAsync(ada, null, ct));
        Assert.Null(root.Folder);
        Assert.Empty(root.Items);
        Assert.Single(root.Folders);
        Assert.Equal(UserDataStatus.Success, await folders.MoveAsync(ada, child, null, ct));
        Assert.Equal(grandchild, Assert.Single((await folders.ListAsync(ada, child, ct))!.Folders).FolderId);
        Assert.Equal(2, (await folders.ListAsync(ada, null, ct))!.Folders.Count);
    }

    [Fact]
    public async Task ShortcutsRecheckPermissionsAndNeverDeleteTheEntity()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        var resolver = new NoteResolver(database.Ada);
        using var services = database.BuildServices(resolver);
        using var scope = services.CreateScope();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();
        var ada = database.Ada;
        var grace = database.Grace;
        var primary = Assert.IsType<Guid>((await folders.CreateAsync(ada, null, "Primary", ct)).FolderId);
        var secondary = Assert.IsType<Guid>((await folders.CreateAsync(ada, null, "Secondary", ct)).FolderId);
        var foreign = Assert.IsType<Guid>((await folders.CreateAsync(grace, null, "Grace", ct)).FolderId);
        var note = new EntityReference("note", "private");

        Assert.Equal(UserDataStatus.NotFound, await folders.LinkAsync(ada, primary, new("unknown", "private"), ct));
        Assert.Equal(UserDataStatus.NotFound, await folders.LinkAsync(ada, primary, new(note.EntityKind, "missing"), ct));
        Assert.Equal(UserDataStatus.NotFound, await folders.LinkAsync(grace, foreign, note, ct));
        Assert.Equal(UserDataStatus.NotFound, await folders.LinkAsync(ada, foreign, note, ct));
        Assert.Equal(UserDataStatus.Success, await folders.LinkAsync(ada, primary, note, ct));
        Assert.Equal(UserDataStatus.Conflict, await folders.LinkAsync(ada, primary, note, ct));
        Assert.Equal(UserDataStatus.Success, await folders.LinkAsync(ada, secondary, note, ct));
        Assert.Equal(note, Assert.Single((await folders.ListAsync(ada, primary, ct))!.Items).Entity);

        resolver.AllowRead = false;
        Assert.Empty((await folders.ListAsync(ada, primary, ct))!.Items);
        Assert.Equal(UserDataStatus.Conflict, await folders.DeleteAsync(ada, primary, ct));
        Assert.Equal(UserDataStatus.NotFound, await folders.ClearItemsAsync(grace, primary, ct));
        Assert.Equal(UserDataStatus.Success, await folders.UnlinkAsync(ada, primary, new(note.EntityKind, "missing"), ct));
        Assert.Equal(UserDataStatus.Success, await folders.UnlinkAsync(ada, primary, note, ct));
        Assert.Equal(UserDataStatus.Success, await folders.DeleteAsync(ada, primary, ct));
        resolver.AllowRead = true;
        Assert.Equal(note, Assert.Single((await folders.ListAsync(ada, secondary, ct))!.Items).Entity);
        Assert.Equal(UserDataStatus.Success, await folders.ClearItemsAsync(ada, secondary, ct));
        Assert.True(await resolver.CanReadAsync(ada, note.EntityKey, ct));
        Assert.Equal(UserDataStatus.Success, await folders.DeleteAsync(ada, secondary, ct));
    }

    [Fact]
    public async Task DeletingIdentityUserCascadesAcrossProfilesFoldersAndItems()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        using var services = database.BuildServices(new NoteResolver(database.Ada));
        using var scope = services.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();
        var ada = database.Ada;
        var grace = database.Grace;
        var profile = new TestProfile("Ada", new ProfilePreferences("en-GB", true));
        Assert.Equal(UserDataStatus.Success, (await profiles.SaveAsync(ada, profile, null, ct)).Status);
        var root = Assert.IsType<Guid>((await folders.CreateAsync(ada, null, "root", ct)).FolderId);
        var child = Assert.IsType<Guid>((await folders.CreateAsync(ada, root, "child", ct)).FolderId);
        Assert.Equal(UserDataStatus.Success, await folders.LinkAsync(ada, child, new("note", "private"), ct));
        Assert.Equal(UserDataStatus.Success, (await folders.CreateAsync(grace, null, "unrelated", ct)).Status);

        using var connection = database.Provide();
        await connection.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM aspnetusers WHERE Id = @Id", new { Id = ada.ToString("D") }, cancellationToken: ct));
        Assert.Null(await profiles.GetAsync(ada, ct));
        Assert.Null(await folders.ListAsync(ada, child, ct));
        Assert.Empty((await folders.ListAsync(ada, null, ct))!.Folders);
        Assert.Single((await folders.ListAsync(grace, null, ct))!.Folders);
        Assert.Equal(0, await connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM identity_folder_items", cancellationToken: ct)));
    }

    [Fact]
    public async Task StoresSupportStringAndNumericIdentityKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        using var textDatabase = new UserDataDatabase();
        await textDatabase.SetUpAsync(ct);
        await CheckKeyAsync(textDatabase, textDatabase.Ada.ToString("D"), ct);

        using var numericDatabase = new UserDataDatabase();
        using var connection = numericDatabase.Provide();
        await connection.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "CREATE TABLE aspnetusers (Id INTEGER PRIMARY KEY); INSERT INTO aspnetusers VALUES (42), (5000000000);",
            cancellationToken: ct));
        await SqliteUserDataSchema.ApplyProfilesAsync(connection, ct);
        await SqliteUserDataSchema.ApplyFoldersAsync(connection, ct);
        await CheckKeyAsync(numericDatabase, 42, ct);
        await CheckKeyAsync(numericDatabase, 5_000_000_000L, ct);
    }

    private static async Task CheckKeyAsync<TKey>(UserDataDatabase database, TKey key, CancellationToken cancellationToken)
        where TKey : notnull
    {
        var collection = new ServiceCollection();
        collection.AddSingleton<IIdentityDbConnectionProvider<SqliteConnection>>(database);
        collection.AddSqliteUserProfiles<TKey, TestProfile>(static _ => true);
        collection.AddSqliteUserFolders<TKey>();
        using var services = collection.BuildServiceProvider();
        using var scope = services.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<TKey, TestProfile>>();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<TKey>>();
        var profile = new TestProfile("Ada", new ProfilePreferences("en-GB", true));
        Assert.Equal(UserDataStatus.Success, (await profiles.SaveAsync(key, profile, null, cancellationToken)).Status);
        Assert.Equal(profile, (await profiles.GetAsync(key, cancellationToken))?.Profile);
        Assert.Equal(UserDataStatus.Success, (await folders.CreateAsync(key, null, "Root", cancellationToken)).Status);
        Assert.Single((await folders.ListAsync(key, null, cancellationToken))!.Folders);
    }

    private sealed record TestProfile(string Name, ProfilePreferences Preferences);

    private sealed record ProfilePreferences(string Locale, bool Notify);

    private sealed class NoteResolver(Guid account) : IFolderEntityResolver<Guid>
    {
        public string EntityKind => "note";

        public bool AllowRead { get; set; } = true;

        public ValueTask<bool> CanReadAsync(Guid ownerId, string entityKey, CancellationToken cancellationToken)
            => ValueTask.FromResult(AllowRead && ownerId == account && string.Equals(entityKey, "private", StringComparison.Ordinal));
    }

    private sealed class UserDataDatabase : IIdentityDbConnectionProvider<SqliteConnection>, IDisposable
    {
        private readonly string _path = Path.GetTempFileName();

        public Guid Ada { get; } = Guid.NewGuid();

        public Guid Grace { get; } = Guid.NewGuid();

        public SqliteConnection Provide() => new(new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Pooling = false,
            ForeignKeys = true,
        }.ToString());

        public async Task SetUpAsync(CancellationToken cancellationToken)
        {
            using var connection = Provide();
            await connection.OpenAsync(cancellationToken);
            await connection.ExecuteAsync(new CommandDefinition(
                "CREATE TABLE aspnetusers (Id TEXT NOT NULL PRIMARY KEY); INSERT INTO aspnetusers VALUES (@Ada), (@Grace);",
                new { Ada = Ada.ToString("D"), Grace = Grace.ToString("D") },
                cancellationToken: cancellationToken));
            await SqliteUserDataSchema.ApplyProfilesAsync(connection, cancellationToken);
            await SqliteUserDataSchema.ApplyFoldersAsync(connection, cancellationToken);
        }

        public ServiceProvider BuildServices(
            IFolderEntityResolver<Guid>? resolver = null,
            int schemaVersion = 1,
            Func<int, JsonElement, TestProfile>? readOlderProfile = null)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IIdentityDbConnectionProvider<SqliteConnection>>(this);
            services.AddSqliteUserProfiles<Guid, TestProfile>(
                static p => !string.IsNullOrWhiteSpace(p.Name), schemaVersion, readOlderProfile);
            services.AddSqliteUserFolders<Guid>();
            if (resolver is not null)
            {
                services.AddSingleton(resolver);
            }

            return services.BuildServiceProvider();
        }

#pragma warning disable SCS0018, SEC0116 // Only the path returned by Path.GetTempFileName is deleted.
        public void Dispose() => File.Delete(_path);
#pragma warning restore SCS0018, SEC0116
    }
}
