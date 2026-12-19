using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.IntegrationTest.Fixtures;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using AwesomeAssertions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.IntegrationTest;

[Collection(SqlServerJwtCollection.Name)]
public sealed class SqlServerUserDataIntegrationTests(SqlServerJwtFixture fixture)
{
    [Fact]
    public async Task DefaultMigrationScriptsMatchSchemaHelperAndValidateIdentifiersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var profilesScript = await ReadNormalizedScriptAsync("SqlScripts.IdentityUserProfiles.sql", ct);
        var foldersScript = await ReadNormalizedScriptAsync("SqlScripts.IdentityUserFolders.sql", ct);

        profilesScript.Should().Be(SqlServerUserDataSchema.BuildCreateProfilesSql().ReplaceLineEndings("\n"));
        foldersScript.Should().Be(SqlServerUserDataSchema.BuildCreateFoldersSql().ReplaceLineEndings("\n"));

        FluentActions.Invoking(() => SqlServerUserDataSchema.BuildProfilesStatements(
            options: new UserDataStoreOptions { SchemaName = "bad; DROP TABLE AspNetUsers" }))
            .Should().ThrowExactly<ArgumentException>();
        FluentActions.Invoking(() => SqlServerUserDataSchema.BuildFoldersStatements(
            options: new UserDataStoreOptions { UserIdColumnType = "INT; DROP TABLE AspNetUsers" }))
            .Should().ThrowExactly<ArgumentException>();
    }

    [Fact]
    public async Task ProfilesRoundTripOptimisticConcurrencyAndSchemaEvolutionWorkAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var schema = CreateSchemaName("prof");
        var ada = Guid.NewGuid();
        var grace = Guid.NewGuid();
        await SetUpGuidUsersAsync(schema, ada, grace, ct);

        await using var v1Services = BuildGuidServices(schema);
        await using var v1Scope = v1Services.CreateAsyncScope();
        var v1Profiles = v1Scope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var initial = new TestProfile("Ada", new ProfilePreferences("en-GB", Notify: true));

        (await v1Profiles.GetAsync(ada, ct)).Should().BeNull();
        (await v1Profiles.SaveAsync(ada, initial with { Name = " " }, expectedRevision: null, ct)).Status.Should().Be(UserDataStatus.InvalidInput);
        (await v1Profiles.SaveAsync(ada, initial with { Name = new string('x', 65536) }, expectedRevision: null, ct)).Status.Should().Be(UserDataStatus.InvalidInput);
        (await v1Profiles.SaveAsync(Guid.NewGuid(), initial, expectedRevision: null, ct)).Status.Should().Be(UserDataStatus.Conflict);

        var creates = await Task.WhenAll(
            Task.Run(() => v1Profiles.SaveAsync(ada, initial, expectedRevision: null, ct), ct),
            Task.Run(() => v1Profiles.SaveAsync(ada, initial, expectedRevision: null, ct), ct));
        var created = creates.Should().ContainSingle(r => r.Status == UserDataStatus.Success).Which.Profile!;
        creates.Should().ContainSingle(r => r.Status == UserDataStatus.Conflict);
        (await v1Profiles.GetAsync(ada, ct)).Should().Be(created);
        (await v1Profiles.GetAsync(grace, ct)).Should().BeNull();
        (await v1Profiles.SaveAsync(grace, initial, created.Revision, ct)).Status.Should().Be(UserDataStatus.Conflict);

        var updates = await Task.WhenAll(
            Task.Run(() => v1Profiles.SaveAsync(ada, initial with { Name = "first" }, created.Revision, ct), ct),
            Task.Run(() => v1Profiles.SaveAsync(ada, initial with { Name = "second" }, created.Revision, ct), ct));
        var updated = updates.Should().ContainSingle(r => r.Status == UserDataStatus.Success).Which.Profile!;
        updates.Should().ContainSingle(r => r.Status == UserDataStatus.Conflict);
        updated.Revision.Should().NotBe(created.Revision);

        await using var v2Services = BuildGuidServices(
            schema,
            schemaVersion: 2,
            readOlderProfile: static (version, json) =>
            {
                version.Should().Be(1);
                return new TestProfile(json.GetProperty("Name").GetString()!, new ProfilePreferences("fr-FR", Notify: false));
            });
        await using var v2Scope = v2Services.CreateAsyncScope();
        var v2Profiles = v2Scope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var read = (await v2Profiles.GetAsync(ada, ct)).Should().BeOfType<UserProfile<TestProfile>>().Which;
        read.SchemaVersion.Should().Be(1);
        read.Profile.Preferences.Locale.Should().Be("fr-FR");

        var upgraded = (await v2Profiles.SaveAsync(ada, read.Profile, read.Revision, ct)).Profile!;
        upgraded.SchemaVersion.Should().Be(2);
        (await v1Profiles.SaveAsync(ada, initial, upgraded.Revision, ct)).Status.Should().Be(UserDataStatus.Conflict);
        await FluentActions.Awaiting(() => v1Profiles.GetAsync(ada, ct)).Should().ThrowExactlyAsync<InvalidOperationException>();

        await VerifyNativeJsonColumnAndLargePayloadAsync(schema, ada, grace, v2Profiles, upgraded, ct);
    }

    [Fact]
    public async Task FoldersEnforceOwnerIsolationAndRejectConcurrentCyclesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var schema = CreateSchemaName("fold");
        var ada = Guid.NewGuid();
        var grace = Guid.NewGuid();
        await SetUpGuidUsersAsync(schema, ada, grace, ct);

        await using var services = BuildGuidServices(schema);
        await using var scope = services.CreateAsyncScope();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();

        var rootA = AssertCreated(await folders.CreateAsync(ada, parentFolderId: null, "A", ct));
        var rootB = AssertCreated(await folders.CreateAsync(ada, parentFolderId: null, "B", ct));
        var foreign = AssertCreated(await folders.CreateAsync(grace, parentFolderId: null, "Grace", ct));
        var child = AssertCreated(await folders.CreateAsync(ada, rootA, "Child", ct));
        var duplicateNameSibling = AssertCreated(await folders.CreateAsync(ada, rootB, "Child", ct));
        var grandchild = AssertCreated(await folders.CreateAsync(ada, child, "Grandchild", ct));

        (await folders.CreateAsync(Guid.NewGuid(), parentFolderId: null, "Ghost", ct)).Status.Should().Be(UserDataStatus.NotFound);
        (await folders.ListAsync(grace, rootA, ct)).Should().BeNull();
        (await folders.CreateAsync(ada, foreign, "foreign child", ct)).Status.Should().Be(UserDataStatus.NotFound);
        (await folders.MoveAsync(ada, rootA, foreign, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.MoveAsync(grace, rootA, parentFolderId: null, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.MoveAsync(ada, Guid.NewGuid(), rootA, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.MoveAsync(ada, rootA, Guid.NewGuid(), ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.RenameAsync(grace, rootA, "foreign edit", ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.DeleteAsync(grace, rootA, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.RenameAsync(ada, rootA, " ", ct)).Should().Be(UserDataStatus.InvalidInput);
        (await folders.RenameAsync(ada, rootA, " Renamed ", ct)).Should().Be(UserDataStatus.Success);
        ((await folders.ListAsync(ada, rootA, ct))?.Folder?.Name).Should().Be("Renamed");

        await VerifySubfolderAndRootMovesAsync(folders, ada, rootA, rootB, child, grandchild, duplicateNameSibling, ct);
        await VerifyCycleRejectionsAsync(folders, ada, rootA, rootB, child, grandchild, ct);
    }

    [Fact]
    public async Task ShortcutsAreCaseSensitiveAndRecheckPermissionsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var schema = CreateSchemaName("item");
        var ada = Guid.NewGuid();
        var grace = Guid.NewGuid();
        await SetUpGuidUsersAsync(schema, ada, grace, ct);

        var lowerResolver = new NoteResolver("note", ada);
        var upperResolver = new NoteResolver("Note", ada);
        await using var services = BuildGuidServices(schema, resolvers: [lowerResolver, upperResolver]);
        await using var scope = services.CreateAsyncScope();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();

        var primary = AssertCreated(await folders.CreateAsync(ada, parentFolderId: null, "Primary", ct));
        var foreign = AssertCreated(await folders.CreateAsync(grace, parentFolderId: null, "Grace", ct));

        var noteUpper = new EntityReference("note", "Private");
        var noteLower = new EntityReference("note", "private");
        var kindUpper = new EntityReference("Note", "private");

        (await folders.LinkAsync(ada, primary, new EntityReference("unknown", "private"), ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.LinkAsync(grace, foreign, noteLower, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.LinkAsync(ada, primary, noteUpper, ct)).Should().Be(UserDataStatus.Success);
        (await folders.LinkAsync(ada, primary, noteLower, ct)).Should().Be(UserDataStatus.Success);
        (await folders.LinkAsync(ada, primary, kindUpper, ct)).Should().Be(UserDataStatus.Success);
        (await folders.LinkAsync(ada, primary, noteUpper, ct)).Should().Be(UserDataStatus.Conflict);

        var listed = await folders.ListAsync(ada, primary, ct);
        listed!.Items.Select(static i => i.Entity).Should().BeEquivalentTo([noteUpper, noteLower, kindUpper]);

        lowerResolver.AllowRead = false;
        (await folders.ListAsync(ada, primary, ct))!.Items.Select(static i => i.Entity).Should().Equal(kindUpper);
        (await folders.DeleteAsync(ada, primary, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.UnlinkAsync(ada, primary, noteUpper, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ClearItemsAsync(ada, primary, ct)).Should().Be(UserDataStatus.Success);
        (await folders.DeleteAsync(ada, primary, ct)).Should().Be(UserDataStatus.Success);
    }

    [Fact]
    public async Task DeletingIdentityUserCascadesAcrossProfilesNestedFoldersAndItemsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var schema = CreateSchemaName("casc");
        var ada = Guid.NewGuid();
        var grace = Guid.NewGuid();
        await SetUpGuidUsersAsync(schema, ada, grace, ct);

        var resolver = new NoteResolver("note", ada);
        await using var services = BuildGuidServices(schema, resolvers: [resolver]);
        await using var scope = services.CreateAsyncScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, TestProfile>>();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();

        (await profiles.SaveAsync(ada, new TestProfile("Ada", new ProfilePreferences("en-GB", Notify: true)), expectedRevision: null, ct))
            .Status.Should().Be(UserDataStatus.Success);
        var root = AssertCreated(await folders.CreateAsync(ada, parentFolderId: null, "root", ct));
        var child = AssertCreated(await folders.CreateAsync(ada, root, "child", ct));
        var grandchild = AssertCreated(await folders.CreateAsync(ada, child, "grandchild", ct));
        (await folders.LinkAsync(ada, child, new EntityReference("note", "c1"), ct)).Should().Be(UserDataStatus.Success);
        (await folders.LinkAsync(ada, grandchild, new EntityReference("note", "g1"), ct)).Should().Be(UserDataStatus.Success);
        var graceRoot = AssertCreated(await folders.CreateAsync(grace, parentFolderId: null, "unrelated", ct));

        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            $"DELETE FROM [{schema}].[AspNetUsers] WHERE [Id] = @Id;",
            new { Id = ada },
            cancellationToken: ct));

        (await profiles.GetAsync(ada, ct)).Should().BeNull();
        (await folders.ListAsync(ada, grandchild, ct)).Should().BeNull();
        (await folders.ListAsync(ada, folderId: null, ct))!.Folders.Should().BeEmpty();
        (await folders.ListAsync(grace, graceRoot, ct)).Should().NotBeNull();
        var remainingItems = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"SELECT COUNT(*) FROM [{schema}].[IdentityFolderItems];",
            cancellationToken: ct));
        remainingItems.Should().Be(0);
    }

    [Fact]
    public async Task StoresSupportStringInt32AndInt64IdentityKeysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await VerifyKeyTypeAsync("str", "NVARCHAR(450)", "user-string-key-42", ct);
        await VerifyKeyTypeAsync("int", "INT", 42, ct);
        await VerifyKeyTypeAsync("lng", "BIGINT", 5_000_000_000L, ct);
    }

    private static async Task VerifySubfolderAndRootMovesAsync(
        IUserFolderStore<Guid> folders,
        Guid ada,
        Guid rootA,
        Guid rootB,
        Guid child,
        Guid grandchild,
        Guid duplicateNameSibling,
        CancellationToken ct)
    {
        (await folders.MoveAsync(ada, child, rootB, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, rootA, ct))!.Folders.Should().BeEmpty();
        var underRootB = (await folders.ListAsync(ada, rootB, ct))!.Folders;
        underRootB.Select(static f => f.FolderId).Should().BeEquivalentTo([duplicateNameSibling, child]);
        underRootB.Single(f => f.FolderId == child).ParentFolderId.Should().Be(rootB);
        (await folders.ListAsync(ada, child, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(grandchild);
        (await folders.MoveAsync(ada, child, rootB, ct)).Should().Be(UserDataStatus.Success);

        (await folders.MoveAsync(ada, grandchild, rootA, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, child, ct))!.Folders.Should().BeEmpty();
        (await folders.ListAsync(ada, rootA, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(grandchild);
        (await folders.MoveAsync(ada, grandchild, child, ct)).Should().Be(UserDataStatus.Success);

        (await folders.MoveAsync(ada, child, parentFolderId: null, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, rootB, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(duplicateNameSibling);
        var rootAfterMove = (await folders.ListAsync(ada, folderId: null, ct))!.Folders;
        rootAfterMove.Select(static f => f.FolderId).Should().BeEquivalentTo([rootA, rootB, child]);
        rootAfterMove.Single(f => f.FolderId == child).ParentFolderId.Should().BeNull();
        (await folders.ListAsync(ada, child, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(grandchild);
        (await folders.MoveAsync(ada, child, parentFolderId: null, ct)).Should().Be(UserDataStatus.Success);

        (await folders.MoveAsync(ada, child, rootA, ct)).Should().Be(UserDataStatus.Success);
    }

    private static async Task VerifyCycleRejectionsAsync(
        IUserFolderStore<Guid> folders,
        Guid ada,
        Guid rootA,
        Guid rootB,
        Guid child,
        Guid grandchild,
        CancellationToken ct)
    {
        (await folders.MoveAsync(ada, rootA, rootA, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.MoveAsync(ada, rootA, child, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.MoveAsync(ada, rootA, grandchild, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.MoveAsync(ada, child, grandchild, ct)).Should().Be(UserDataStatus.Conflict);
        ((await folders.ListAsync(ada, rootA, ct))?.Folder?.ParentFolderId).Should().BeNull();
        ((await folders.ListAsync(ada, child, ct))?.Folder?.ParentFolderId).Should().Be(rootA);
        ((await folders.ListAsync(ada, grandchild, ct))?.Folder?.ParentFolderId).Should().Be(child);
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
    }

    private static string CreateSchemaName(string prefix) => $"ud_{prefix}_{Guid.NewGuid():N}"[..24];

    private static Guid AssertCreated(FolderCreationResult result)
    {
        result.Status.Should().Be(UserDataStatus.Success);
        result.FolderId.Should().NotBeNull();
        return result.FolderId.Value;
    }

    private static async Task<string> ReadNormalizedScriptAsync(string resourceName, CancellationToken ct)
    {
        await using var stream = typeof(SqlServerUserDataIntegrationTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded script {resourceName}.");
        using var reader = new StreamReader(stream);
        var lines = (await reader.ReadToEndAsync(ct)).ReplaceLineEndings("\n").Split('\n');
        var body = string.Join('\n', lines.SkipWhile(static line => line.StartsWith("--", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(line)));
        return body.Trim();
    }

    private async Task VerifyNativeJsonColumnAndLargePayloadAsync(
        string schema,
        Guid ada,
        Guid grace,
        IUserProfileStore<Guid, TestProfile> profiles,
        UserProfile<TestProfile> current,
        CancellationToken ct)
    {
        await using (var connection = new SqlConnection(fixture.ConnectionString))
        {
            await connection.OpenAsync(ct);
            var columnType = await connection.ExecuteScalarAsync<string>(new CommandDefinition(
                """
                SELECT TYPE_NAME(c.user_type_id)
                FROM sys.columns c
                INNER JOIN sys.tables t ON c.object_id = t.object_id
                INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
                WHERE s.name = @Schema AND t.name = N'IdentityUserProfiles' AND c.name = N'ProfileJson';
                """,
                new { Schema = schema },
                cancellationToken: ct));
            columnType.Should().Be("json");

            await FluentActions.Awaiting(() => connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO [{schema}].[IdentityUserProfiles] ([UserId], [ProfileJson], [SchemaVersion], [Revision], [UpdatedAt]) VALUES (@Id, N'not-json', 1, @Rev, 1);",
                new { Id = grace, Rev = Guid.NewGuid() },
                cancellationToken: ct)))
                .Should().ThrowAsync<SqlException>();
        }

        // Verify payloads > 4000 characters and Unicode characters round-trip through SQL Server 2025 native JSON.
        var largeProfile = new TestProfile(
            "Ada Łódź " + new string('a', 12000),
            new ProfilePreferences("pl-PL", Notify: true));
        var saved = await profiles.SaveAsync(ada, largeProfile, current.Revision, ct);
        saved.Status.Should().Be(UserDataStatus.Success);
        (await profiles.GetAsync(ada, ct))!.Profile.Should().Be(largeProfile);
    }

    private async Task SetUpGuidUsersAsync(string schema, Guid ada, Guid grace, CancellationToken ct)
    {
        var options = new UserDataStoreOptions { SchemaName = schema };
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            EXEC(N'CREATE SCHEMA [{schema}]');
            CREATE TABLE [{schema}].[AspNetUsers] ([Id] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY);
            INSERT INTO [{schema}].[AspNetUsers] ([Id]) VALUES (@Ada), (@Grace);
            """,
            new { Ada = ada, Grace = grace },
            cancellationToken: ct));

        await SqlServerUserDataSchema.ApplyProfilesAsync<Guid>(connection, options, ct);
        await SqlServerUserDataSchema.ApplyProfilesAsync<Guid>(connection, options, ct);
        await SqlServerUserDataSchema.ApplyFoldersAsync<Guid>(connection, options, ct);
        await SqlServerUserDataSchema.ApplyFoldersAsync<Guid>(connection, options, ct);
    }

    private ServiceProvider BuildGuidServices(
        string schema,
        IEnumerable<IFolderEntityResolver<Guid>>? resolvers = null,
        int schemaVersion = 1,
        Func<int, JsonElement, TestProfile>? readOlderProfile = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IIdentityDbConnectionProvider<SqlConnection>>(new SqlProvider(fixture.ConnectionString));
        services.AddSqlServerUserProfiles<Guid, TestProfile>(
            static p => !string.IsNullOrWhiteSpace(p.Name),
            schemaVersion,
            readOlderProfile,
            o => o.SchemaName = schema);
        services.AddSqlServerUserFolders<Guid>(o => o.SchemaName = schema);
        if (resolvers is not null)
        {
            foreach (var resolver in resolvers)
            {
                services.AddSingleton(resolver);
            }
        }

        return services.BuildServiceProvider();
    }

    private async Task VerifyKeyTypeAsync<TKey>(string prefix, string sqlType, TKey key, CancellationToken ct)
        where TKey : notnull
    {
        var schema = CreateSchemaName(prefix);
        var options = new UserDataStoreOptions { SchemaName = schema };
        await using (var connection = new SqlConnection(fixture.ConnectionString))
        {
            await connection.OpenAsync(ct);
            await connection.ExecuteAsync(new CommandDefinition(
                $"""
                EXEC(N'CREATE SCHEMA [{schema}]');
                CREATE TABLE [{schema}].[AspNetUsers] ([Id] {sqlType} NOT NULL PRIMARY KEY);
                INSERT INTO [{schema}].[AspNetUsers] ([Id]) VALUES (@Id);
                """,
                new { Id = key },
                cancellationToken: ct));
            await SqlServerUserDataSchema.ApplyProfilesAsync<TKey>(connection, options, ct);
            await SqlServerUserDataSchema.ApplyFoldersAsync<TKey>(connection, options, ct);
        }

        var services = new ServiceCollection();
        services.AddSingleton<IIdentityDbConnectionProvider<SqlConnection>>(new SqlProvider(fixture.ConnectionString));
        services.AddSqlServerUserProfiles<TKey, TestProfile>(static _ => true, configure: o => o.SchemaName = schema);
        services.AddSqlServerUserFolders<TKey>(o => o.SchemaName = schema);
        await using var sp = services.BuildServiceProvider();
        await using var scope = sp.CreateAsyncScope();

        var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<TKey, TestProfile>>();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<TKey>>();
        var profile = new TestProfile("Ada", new ProfilePreferences("en-GB", Notify: true));

        (await profiles.SaveAsync(key, profile, expectedRevision: null, ct)).Status.Should().Be(UserDataStatus.Success);
        ((await profiles.GetAsync(key, ct))?.Profile).Should().Be(profile);
        var created = await folders.CreateAsync(key, parentFolderId: null, "Root", ct);
        created.Status.Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(key, folderId: null, ct))!.Folders.Should().ContainSingle();
    }

    private sealed record TestProfile(string Name, ProfilePreferences Preferences);

    private sealed record ProfilePreferences(string Locale, bool Notify);

    private sealed class NoteResolver(string entityKind, Guid account) : IFolderEntityResolver<Guid>
    {
        public string EntityKind { get; } = entityKind;

        public bool AllowRead { get; set; } = true;

        public ValueTask<bool> CanReadAsync(Guid ownerId, string entityKey, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AllowRead && ownerId == account && !string.IsNullOrWhiteSpace(entityKey));
    }

    private sealed class SqlProvider(string connectionString) : IIdentityDbConnectionProvider<SqlConnection>
    {
        public SqlConnection Provide() => new(connectionString);
    }
}
