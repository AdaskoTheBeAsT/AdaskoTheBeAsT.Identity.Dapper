using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using AwesomeAssertions;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational.IntegrationTest;

public sealed class SqliteUserDataTests
{
    [Fact]
    public async Task ProfilesRoundTripNestedDataAndRejectConcurrentAndStaleWritesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        await using var services = database.BuildServices();
        await using var scope = services.CreateAsyncScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var initial = new TestProfile("Ada", new ProfilePreferences("en-GB", Notify: true));

        (await profiles.GetAsync(database.Ada, ct)).Should().BeNull();
        (await profiles.SaveAsync(database.Ada, initial with { Name = " " }, expectedRevision: null, ct)).Status.Should().Be(UserDataStatus.InvalidInput);
        (await profiles.SaveAsync(database.Ada, initial with { Name = new string('x', 65536) }, expectedRevision: null, ct)).Status.Should().Be(UserDataStatus.InvalidInput);
        var creates = await Task.WhenAll(
            Task.Run(() => profiles.SaveAsync(database.Ada, initial, expectedRevision: null, ct), ct),
            Task.Run(() => profiles.SaveAsync(database.Ada, initial, expectedRevision: null, ct), ct));

        var created = creates.Should().ContainSingle(r => r.Status == UserDataStatus.Success).Which;
        creates.Should().ContainSingle(r => r.Status == UserDataStatus.Conflict);
        var saved = created.Profile.Should().BeOfType<UserProfile<TestProfile>>().Which;
        (await profiles.GetAsync(database.Ada, ct)).Should().Be(saved);
        saved.Profile.Should().Be(initial);
        (await profiles.GetAsync(database.Grace, ct)).Should().BeNull();
        (await profiles.SaveAsync(database.Grace, initial, saved.Revision, ct)).Status.Should().Be(UserDataStatus.Conflict);

        var updates = await Task.WhenAll(
            Task.Run(() => profiles.SaveAsync(database.Ada, initial with { Name = "first" }, saved.Revision, ct), ct),
            Task.Run(() => profiles.SaveAsync(database.Ada, initial with { Name = "second" }, saved.Revision, ct), ct));
        var updated = updates.Should().ContainSingle(r => r.Status == UserDataStatus.Success).Which;
        updates.Should().ContainSingle(r => r.Status == UserDataStatus.Conflict);
        (updated.Profile?.Revision).Should().NotBe(saved.Revision);
        (await profiles.GetAsync(database.Ada, ct)).Should().Be(updated.Profile);
    }

    [Fact]
    public async Task ProfileEvolutionReadsOlderJsonAndPreventsDowngradingItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        await using var oldServices = database.BuildServices();
        await using var oldScope = oldServices.CreateAsyncScope();
        var oldStore = oldScope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var original = new TestProfile("Ada", new ProfilePreferences("en-GB", Notify: true));
        var oldProfile = (await oldStore.SaveAsync(database.Ada, original, expectedRevision: null, ct)).Profile.Should().BeOfType<UserProfile<TestProfile>>().Which;

        await using var newServices = database.BuildServices(
            schemaVersion: 2,
            readOlderProfile: static (version, json) =>
            {
                version.Should().Be(1);
                return new TestProfile(json.GetProperty("Name").GetString()!, new ProfilePreferences("fr-FR", Notify: false));
            });
        await using var newScope = newServices.CreateAsyncScope();
        var newStore = newScope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var read = (await newStore.GetAsync(database.Ada, ct)).Should().BeOfType<UserProfile<TestProfile>>().Which;
        read.Revision.Should().Be(oldProfile.Revision);
        read.SchemaVersion.Should().Be(1);
        read.Profile.Preferences.Locale.Should().Be("fr-FR");

        var upgraded = (await newStore.SaveAsync(database.Ada, read.Profile, read.Revision, ct)).Profile.Should().BeOfType<UserProfile<TestProfile>>().Which;
        upgraded.SchemaVersion.Should().Be(2);
        (await newStore.GetAsync(database.Ada, ct)).Should().Be(upgraded);
        (await oldStore.SaveAsync(database.Ada, original, upgraded.Revision, ct)).Status.Should().Be(UserDataStatus.Conflict);
        await FluentActions.Awaiting(() => oldStore.GetAsync(database.Ada, ct)).Should().ThrowExactlyAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task FolderMovesAreOwnerScopedAndRejectConcurrentCyclesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        await using var services = database.BuildServices();
        await using var scope = services.CreateAsyncScope();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();
        var ada = database.Ada;
        var grace = database.Grace;
        var rootA = AssertCreated(await folders.CreateAsync(ada, parentFolderId: null, "A", ct));
        var rootB = AssertCreated(await folders.CreateAsync(ada, parentFolderId: null, "B", ct));
        var foreign = AssertCreated(await folders.CreateAsync(grace, parentFolderId: null, "Grace", ct));
        var child = AssertCreated(await folders.CreateAsync(ada, rootA, "child", ct));
        var grandchild = AssertCreated(await folders.CreateAsync(ada, child, "grandchild", ct));

        (await folders.ListAsync(grace, rootA, ct)).Should().BeNull();
        (await folders.CreateAsync(ada, foreign, "foreign child", ct)).Status.Should().Be(UserDataStatus.NotFound);
        (await folders.MoveAsync(ada, rootA, foreign, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.RenameAsync(grace, rootA, "foreign edit", ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.DeleteAsync(grace, rootA, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.RenameAsync(ada, rootA, " ", ct)).Should().Be(UserDataStatus.InvalidInput);
        (await folders.RenameAsync(ada, rootA, " Renamed ", ct)).Should().Be(UserDataStatus.Success);
        ((await folders.ListAsync(ada, rootA, ct))?.Folder?.Name).Should().Be("Renamed");

        await VerifySubfolderMovesAndCyclesAsync(folders, ada, rootA, rootB, child, grandchild, ct);
    }

    [Fact]
    public async Task ShortcutsRecheckPermissionsAndNeverDeleteTheEntityAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        var resolver = new NoteResolver(database.Ada);
        await using var services = database.BuildServices(resolver);
        await using var scope = services.CreateAsyncScope();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();
        var ada = database.Ada;
        var grace = database.Grace;
        var primary = AssertCreated(await folders.CreateAsync(ada, parentFolderId: null, "Primary", ct));
        var secondary = AssertCreated(await folders.CreateAsync(ada, parentFolderId: null, "Secondary", ct));
        var foreign = AssertCreated(await folders.CreateAsync(grace, parentFolderId: null, "Grace", ct));
        var note = new EntityReference("note", "private");

        (await folders.LinkAsync(ada, primary, new("unknown", "private"), ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.LinkAsync(ada, primary, new(note.EntityKind, "missing"), ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.LinkAsync(grace, foreign, note, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.LinkAsync(ada, foreign, note, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.LinkAsync(ada, primary, note, ct)).Should().Be(UserDataStatus.Success);
        (await folders.LinkAsync(ada, primary, note, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.LinkAsync(ada, secondary, note, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, primary, ct))!.Items.Should().ContainSingle().Which.Entity.Should().Be(note);

        resolver.AllowRead = false;
        (await folders.ListAsync(ada, primary, ct))!.Items.Should().BeEmpty();
        (await folders.DeleteAsync(ada, primary, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.ClearItemsAsync(grace, primary, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.UnlinkAsync(ada, primary, new(note.EntityKind, "missing"), ct)).Should().Be(UserDataStatus.Success);
        (await folders.UnlinkAsync(ada, primary, note, ct)).Should().Be(UserDataStatus.Success);
        (await folders.DeleteAsync(ada, primary, ct)).Should().Be(UserDataStatus.Success);
        resolver.AllowRead = true;
        (await folders.ListAsync(ada, secondary, ct))!.Items.Should().ContainSingle().Which.Entity.Should().Be(note);
        (await folders.ClearItemsAsync(ada, secondary, ct)).Should().Be(UserDataStatus.Success);
        (await resolver.CanReadAsync(ada, note.EntityKey, ct)).Should().BeTrue();
        (await folders.DeleteAsync(ada, secondary, ct)).Should().Be(UserDataStatus.Success);
    }

    [Fact]
    public async Task DeletingIdentityUserCascadesAcrossProfilesFoldersAndItemsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        using var database = new UserDataDatabase();
        await database.SetUpAsync(ct);
        await using var services = database.BuildServices(new NoteResolver(database.Ada));
        await using var scope = services.CreateAsyncScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();
        var ada = database.Ada;
        var grace = database.Grace;
        var profile = new TestProfile("Ada", new ProfilePreferences("en-GB", Notify: true));
        (await profiles.SaveAsync(ada, profile, expectedRevision: null, ct)).Status.Should().Be(UserDataStatus.Success);
        var root = AssertCreated(await folders.CreateAsync(ada, parentFolderId: null, "root", ct));
        var child = AssertCreated(await folders.CreateAsync(ada, root, "child", ct));
        (await folders.LinkAsync(ada, child, new("note", "private"), ct)).Should().Be(UserDataStatus.Success);
        (await folders.CreateAsync(grace, parentFolderId: null, "unrelated", ct)).Status.Should().Be(UserDataStatus.Success);

        await using var connection = database.Provide();
        await connection.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM aspnetusers WHERE Id = @Id", new { Id = ada.ToString("D") }, cancellationToken: ct));
        (await profiles.GetAsync(ada, ct)).Should().BeNull();
        (await folders.ListAsync(ada, child, ct)).Should().BeNull();
        (await folders.ListAsync(ada, folderId: null, ct))!.Folders.Should().BeEmpty();
        (await folders.ListAsync(grace, folderId: null, ct))!.Folders.Should().ContainSingle();
        (await connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM identity_folder_items", cancellationToken: ct))).Should().Be(0);
    }

    [Fact]
    public async Task StoresSupportStringAndNumericIdentityKeysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        using var textDatabase = new UserDataDatabase();
        await textDatabase.SetUpAsync(ct);
        await CheckKeyAsync(textDatabase, textDatabase.Ada.ToString("D"), ct);

        using var numericDatabase = new UserDataDatabase();
        await using var connection = numericDatabase.Provide();
        await connection.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "CREATE TABLE aspnetusers (Id INTEGER PRIMARY KEY); INSERT INTO aspnetusers VALUES (42), (5000000000);",
            cancellationToken: ct));
        await SqliteUserDataSchema.ApplyProfilesAsync(connection, ct);
        await SqliteUserDataSchema.ApplyFoldersAsync(connection, ct);
        await CheckKeyAsync(numericDatabase, 42, ct);
        await CheckKeyAsync(numericDatabase, 5_000_000_000L, ct);
    }

    private static async Task VerifySubfolderMovesAndCyclesAsync(
        IUserFolderStore<Guid> folders,
        Guid ada,
        Guid rootA,
        Guid rootB,
        Guid child,
        Guid grandchild,
        CancellationToken ct)
    {
        (await folders.MoveAsync(ada, child, rootB, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, rootA, ct))!.Folders.Should().BeEmpty();
        (await folders.ListAsync(ada, rootB, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(child);
        (await folders.ListAsync(ada, child, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(grandchild);
        (await folders.MoveAsync(ada, child, rootA, ct)).Should().Be(UserDataStatus.Success);

        (await folders.MoveAsync(ada, rootA, rootA, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.MoveAsync(ada, rootA, child, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.MoveAsync(ada, rootA, grandchild, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.DeleteAsync(ada, rootA, ct)).Should().Be(UserDataStatus.Conflict);

        var moves = await Task.WhenAll(
            Task.Run(() => folders.MoveAsync(ada, rootA, rootB, ct), ct),
            Task.Run(() => folders.MoveAsync(ada, rootB, rootA, ct), ct));
        moves.Should().ContainSingle(status => status == UserDataStatus.Success);
        moves.Should().ContainSingle(status => status == UserDataStatus.Conflict);
        var parentA = (await folders.ListAsync(ada, rootA, ct))!.Folder!.ParentFolderId;
        var parentB = (await folders.ListAsync(ada, rootB, ct))!.Folder!.ParentFolderId;
        ((parentA == rootB && parentB is null) ^ (parentB == rootA && parentA is null)).Should().BeTrue();
        var root = (await folders.ListAsync(ada, folderId: null, ct)).Should().BeOfType<FolderContents>().Which;
        root.Folder.Should().BeNull();
        root.Items.Should().BeEmpty();
        root.Folders.Should().ContainSingle();

        (await folders.MoveAsync(ada, child, parentFolderId: null, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, rootA, ct))!.Folders.Should().NotContain(f => f.FolderId == child);
        (await folders.ListAsync(ada, child, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(grandchild);
        (await folders.ListAsync(ada, folderId: null, ct))!.Folders.Count.Should().Be(2);
    }

    private static async Task CheckKeyAsync<TKey>(UserDataDatabase database, TKey key, CancellationToken cancellationToken)
        where TKey : notnull
    {
        var collection = new ServiceCollection();
        collection.AddSingleton<IIdentityDbConnectionProvider<SqliteConnection>>(database);
        collection.AddSqliteUserProfiles<TKey, TestProfile>(static _ => true);
        collection.AddSqliteUserFolders<TKey>();
        await using var services = collection.BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<TKey, TestProfile>>();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<TKey>>();
        var profile = new TestProfile("Ada", new ProfilePreferences("en-GB", Notify: true));
        (await profiles.SaveAsync(key, profile, expectedRevision: null, cancellationToken)).Status.Should().Be(UserDataStatus.Success);
        ((await profiles.GetAsync(key, cancellationToken))?.Profile).Should().Be(profile);
        (await folders.CreateAsync(key, parentFolderId: null, "Root", cancellationToken)).Status.Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(key, folderId: null, cancellationToken))!.Folders.Should().ContainSingle();
    }

    private static Guid AssertCreated(FolderCreationResult result)
    {
        result.Status.Should().Be(UserDataStatus.Success);
        result.FolderId.Should().NotBeNull();
        return result.FolderId.Value;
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
            await using var connection = Provide();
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
