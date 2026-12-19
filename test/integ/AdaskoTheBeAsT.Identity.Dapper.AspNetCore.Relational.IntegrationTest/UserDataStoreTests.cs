using System.Data.Common;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySql.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySql.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySqlConnector.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.MySqlConnector.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Oracle.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Oracle.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.PostgreSql.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.PostgreSql.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.DependencyInjection;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Sqlite.UserData;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using AwesomeAssertions;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Oracle.ManagedDataAccess.Client;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational.IntegrationTest;

public sealed class UserDataStoreTests
{
    [Theory]
    [InlineData("Sqlite", "SQLite")]
    [InlineData("PostgreSql", "PostgreSQL")]
    [InlineData("Oracle", "Oracle")]
    [InlineData("MySql", "MySql")]
    [InlineData("MySqlConnector", "MySql")]
    public async Task DefaultProfilesMigrationScriptMatchesSchemaHelperAsync(string provider, string dialect)
    {
        var ct = TestContext.Current.CancellationToken;
        var sql = await ReadNormalizedScriptAsync($"{dialect}.IdentityUserProfiles.sql", ct);
        var statements = BuildProfilesStatements(provider);
        var expected = FormatExpectedScript(dialect, statements);
        sql.Should().Be(expected);
    }

    [Theory]
    [InlineData("Sqlite", "SQLite")]
    [InlineData("PostgreSql", "PostgreSQL")]
    [InlineData("Oracle", "Oracle")]
    [InlineData("MySql", "MySql")]
    [InlineData("MySqlConnector", "MySql")]
    public async Task DefaultFoldersMigrationScriptMatchesSchemaHelperAsync(string provider, string dialect)
    {
        var ct = TestContext.Current.CancellationToken;
        var sql = await ReadNormalizedScriptAsync($"{dialect}.IdentityUserFolders.sql", ct);
        var statements = BuildFoldersStatements(provider);
        var expected = FormatExpectedScript(dialect, statements);
        sql.Should().Be(expected);
    }

    [Theory]
    [InlineData(UserDataKeyType.Guid, "UUID", "CHAR(36)", "RAW(16)")]
    [InlineData(UserDataKeyType.String, "VARCHAR(450)", "CHAR(36)", "CHAR(36)")]
    [InlineData(UserDataKeyType.Int32, "INTEGER", "INT", "INTEGER")]
    [InlineData(UserDataKeyType.Int64, "BIGINT", "BIGINT", "NUMBER(19)")]
    public void SchemaHelpersGenerateExpectedKeyColumnTypesAcrossProviders(
        UserDataKeyType keyType,
        string pgType,
        string mysqlType,
        string oracleType)
    {
        PostgreSqlUserDataSchema.BuildProfilesStatements(keyType)[0].Should().Contain($"UserId        {pgType}");
        MySqlUserDataSchema.BuildProfilesStatements(keyType)[0].Should().Contain($"UserId        {mysqlType}");
        MySqlConnectorUserDataSchema.BuildProfilesStatements(keyType)[0].Should().Contain($"UserId        {mysqlType}");
        OracleUserDataSchema.BuildProfilesStatements(keyType)[0].Should().Contain($"UserId        {oracleType}");

        PostgreSqlUserDataSchema.BuildFoldersStatements(keyType)[0].Should().Contain($"OwnerUserId    {pgType}");
        MySqlUserDataSchema.BuildFoldersStatements(keyType)[0].Should().Contain($"OwnerUserId    {mysqlType}");
        MySqlConnectorUserDataSchema.BuildFoldersStatements(keyType)[0].Should().Contain($"OwnerUserId    {mysqlType}");
        OracleUserDataSchema.BuildFoldersStatements(keyType)[0].Should().Contain($"OwnerUserId    {oracleType}");
    }

    [Fact]
    public void SchemaHelpersSupportCustomOptionsAndRejectInvalidIdentifiers()
    {
        var custom = new UserDataStoreOptions
        {
            SchemaName = "app_data",
            IdentitySchemaName = "auth",
            IdentityUsersTableName = "custom_users",
            ProfilesTableName = "custom_profiles",
            FoldersTableName = "custom_folders",
            FolderItemsTableName = "custom_items",
            UserIdColumnType = "VARCHAR(128)",
        };

        var pgProfile = PostgreSqlUserDataSchema.BuildProfilesStatements(UserDataKeyType.String, custom)[0];
        pgProfile.Should().Contain("\"app_data\".\"custom_profiles\"");
        pgProfile.Should().Contain("\"auth\".\"custom_users\"");
        pgProfile.Should().Contain("VARCHAR(128)");

        var mysqlFolders = MySqlUserDataSchema.BuildFoldersStatements(UserDataKeyType.String, custom);
        mysqlFolders[0].Should().Contain("`app_data`.`custom_folders`");
        mysqlFolders[0].Should().Contain("`auth`.`custom_users`");
        mysqlFolders[1].Should().Contain("`app_data`.`custom_items`");
        mysqlFolders[1].Should().Contain("COLLATE utf8mb4_bin");

        var oracleFolders = OracleUserDataSchema.BuildFoldersStatements(UserDataKeyType.Guid, custom);
        oracleFolders[0].Should().Contain("\"app_data\".\"custom_folders\"");
        oracleFolders[0].Should().Contain("DEFERRABLE INITIALLY DEFERRED");

        FluentActions.Invoking(() => PostgreSqlUserDataSchema.BuildProfilesStatements(
            options: new UserDataStoreOptions { SchemaName = "bad; DROP TABLE users" }))
            .Should().ThrowExactly<ArgumentException>();
        FluentActions.Invoking(() => MySqlUserDataSchema.BuildProfilesStatements(
            options: new UserDataStoreOptions { ProfilesTableName = "bad-name" }))
            .Should().ThrowExactly<ArgumentException>();
        FluentActions.Invoking(() => OracleUserDataSchema.BuildProfilesStatements(
            options: new UserDataStoreOptions { UserIdColumnType = "VARCHAR2(36); DROP TABLE x" }))
            .Should().ThrowExactly<ArgumentException>();
    }

    [Fact]
    public async Task SqliteCustomOptionsAndCaseSensitiveShortcutsWorkAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.GetTempFileName();
        try
        {
            var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, ForeignKeys = true }.ToString();
            var options = new UserDataStoreOptions
            {
                IdentityUsersTableName = "app_users",
                ProfilesTableName = "app_profiles",
                FoldersTableName = "app_folders",
                FolderItemsTableName = "app_folder_items",
            };
            var ada = Guid.NewGuid();
            await SetUpCustomSqliteAsync(connectionString, options, ada, ct);
            await using var provider = BuildCustomSqliteServices(connectionString, options);
            await using var scope = provider.CreateAsyncScope();

            var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, SampleProfile>>();
            var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();

            var saved = await profiles.SaveAsync(ada, new SampleProfile("Ada"), expectedRevision: null, ct);
            saved.Status.Should().Be(UserDataStatus.Success);
            (await profiles.GetAsync(ada, ct))!.Profile.DisplayName.Should().Be("Ada");

            var folderId = (await folders.CreateAsync(ada, parentFolderId: null, "Docs", ct)).FolderId!.Value;
            (await folders.LinkAsync(ada, folderId, new EntityReference("note", "Item"), ct)).Should().Be(UserDataStatus.Success);
            (await folders.LinkAsync(ada, folderId, new EntityReference("note", "item"), ct)).Should().Be(UserDataStatus.Success);
            (await folders.LinkAsync(ada, folderId, new EntityReference("Note", "item"), ct)).Should().Be(UserDataStatus.Success);
            (await folders.LinkAsync(ada, folderId, new EntityReference("note", "Item"), ct)).Should().Be(UserDataStatus.Conflict);

            var listed = await folders.ListAsync(ada, folderId, ct);
            listed!.Items.Select(static i => i.Entity).Should().BeEquivalentTo(
            [
                new EntityReference("note", "Item"),
                new EntityReference("note", "item"),
                new EntityReference("Note", "item"),
            ]);
        }
        finally
        {
#pragma warning disable SCS0018, SEC0116 // Only the temp file created by Path.GetTempFileName is deleted.
            File.Delete(path);
#pragma warning restore SCS0018, SEC0116
        }
    }

    [Theory]
    [InlineData("Sqlite")]
    [InlineData("PostgreSql")]
    [InlineData("MySql")]
    [InlineData("MySqlConnector")]
    [InlineData("Oracle")]
    public async Task ProviderPersistsUserDataProfilesFoldersAndCascadesAsync(string provider)
    {
        if (!string.Equals(provider, "Sqlite", StringComparison.Ordinal))
        {
            Assert.SkipUnless(
                string.Equals(Environment.GetEnvironmentVariable("IDENTITY_JWT_TEST_CONTAINERS"), "1", StringComparison.Ordinal),
                "Set IDENTITY_JWT_TEST_CONTAINERS=1 to run server providers on a Linux Docker engine.");
        }

        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.StartAsync(provider, ct);
        var ada = Guid.NewGuid();
        var grace = Guid.NewGuid();
        await SeedUsersAndApplySchemaAsync(provider, database, ada, grace, ct);

        var resolverLower = new CaseSensitiveResolver("note");
        var resolverUpper = new CaseSensitiveResolver("Note");
        await using var sp = BuildUserDataServices(provider, database, [resolverLower, resolverUpper]);
        await using var scope = sp.CreateAsyncScope();
        var profiles = scope.ServiceProvider.GetRequiredService<IUserProfileStore<Guid, SampleProfile>>();
        var folders = scope.ServiceProvider.GetRequiredService<IUserFolderStore<Guid>>();

        await VerifyNativeJsonEnforcementAsync(provider, database, grace, ct);
        await ExerciseProfilesAsync(profiles, ada, ct);
        var (grandchild, graceRoot) = await ExerciseFoldersAndShortcutsAsync(folders, ada, grace, ct);

        await DeleteUserAsync(provider, database, ada, ct);
        (await profiles.GetAsync(ada, ct)).Should().BeNull();
        (await folders.ListAsync(ada, grandchild, ct)).Should().BeNull();
        (await folders.ListAsync(ada, folderId: null, ct))!.Folders.Should().BeEmpty();
        (await folders.ListAsync(grace, graceRoot, ct)).Should().NotBeNull();
    }

    private static async Task ExerciseProfilesAsync(
        IUserProfileStore<Guid, SampleProfile> profiles,
        Guid ada,
        CancellationToken ct)
    {
        var creates = await Task.WhenAll(
            Task.Run(() => profiles.SaveAsync(ada, new SampleProfile("Ada"), expectedRevision: null, ct), ct),
            Task.Run(() => profiles.SaveAsync(ada, new SampleProfile("Ada"), expectedRevision: null, ct), ct));
        var created = creates.Should().ContainSingle(r => r.Status == UserDataStatus.Success).Which.Profile!;
        creates.Should().ContainSingle(r => r.Status == UserDataStatus.Conflict);
        (await profiles.GetAsync(ada, ct)).Should().Be(created);

        var updates = await Task.WhenAll(
            Task.Run(() => profiles.SaveAsync(ada, new SampleProfile("Ada-1"), created.Revision, ct), ct),
            Task.Run(() => profiles.SaveAsync(ada, new SampleProfile("Ada-2"), created.Revision, ct), ct));
        var updated = updates.Should().ContainSingle(r => r.Status == UserDataStatus.Success).Which.Profile!;
        updates.Should().ContainSingle(r => r.Status == UserDataStatus.Conflict);
        (await profiles.GetAsync(ada, ct)).Should().Be(updated);

        // Verify > 4000-char Unicode JSON payload round-trips cleanly through native JSON/JSONB columns.
        var largeProfile = new SampleProfile("Ada Łódź " + new string('a', 12000));
        var largeSave = await profiles.SaveAsync(ada, largeProfile, updated.Revision, ct);
        largeSave.Status.Should().Be(UserDataStatus.Success);
        (await profiles.GetAsync(ada, ct))!.Profile.Should().Be(largeProfile);
    }

    private static async Task<(Guid Grandchild, Guid GraceRoot)> ExerciseFoldersAndShortcutsAsync(
        IUserFolderStore<Guid> folders,
        Guid ada,
        Guid grace,
        CancellationToken ct)
    {
        var rootA = (await folders.CreateAsync(ada, parentFolderId: null, "A", ct)).FolderId!.Value;
        var rootB = (await folders.CreateAsync(ada, parentFolderId: null, "B", ct)).FolderId!.Value;
        var child = (await folders.CreateAsync(ada, rootA, "Child", ct)).FolderId!.Value;
        var duplicateNameSibling = (await folders.CreateAsync(ada, rootB, "Child", ct)).FolderId!.Value;
        var grandchild = (await folders.CreateAsync(ada, child, "Grandchild", ct)).FolderId!.Value;
        var temp = (await folders.CreateAsync(ada, parentFolderId: null, "Temp", ct)).FolderId!.Value;
        var graceRoot = (await folders.CreateAsync(grace, parentFolderId: null, "Grace", ct)).FolderId!.Value;

        var deepShortcut = new EntityReference("note", "Deep");
        (await folders.LinkAsync(ada, grandchild, deepShortcut, ct)).Should().Be(UserDataStatus.Success);

        await ExerciseBasicFolderOperationsAsync(folders, ada, grace, rootA, temp, graceRoot, ct);
        await ExerciseFolderMovesAndCyclesAsync(folders, ada, rootA, rootB, child, grandchild, duplicateNameSibling, deepShortcut, ct);
        await ExerciseShortcutsAndClearAsync(folders, ada, child, grandchild, ct);

        return (grandchild, graceRoot);
    }

    private static async Task ExerciseBasicFolderOperationsAsync(
        IUserFolderStore<Guid> folders,
        Guid ada,
        Guid grace,
        Guid rootA,
        Guid temp,
        Guid graceRoot,
        CancellationToken ct)
    {
        (await folders.ListAsync(grace, rootA, ct)).Should().BeNull();
        (await folders.MoveAsync(ada, rootA, graceRoot, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.MoveAsync(grace, rootA, parentFolderId: null, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.MoveAsync(ada, Guid.NewGuid(), rootA, ct)).Should().Be(UserDataStatus.NotFound);
        (await folders.MoveAsync(ada, rootA, Guid.NewGuid(), ct)).Should().Be(UserDataStatus.NotFound);

        (await folders.RenameAsync(ada, temp, "  TempRenamed  ", ct)).Should().Be(UserDataStatus.Success);
        ((await folders.ListAsync(ada, temp, ct))?.Folder?.Name).Should().Be("TempRenamed");
        (await folders.DeleteAsync(ada, rootA, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.DeleteAsync(ada, temp, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, temp, ct)).Should().BeNull();
    }

    private static async Task ExerciseFolderMovesAndCyclesAsync(
        IUserFolderStore<Guid> folders,
        Guid ada,
        Guid rootA,
        Guid rootB,
        Guid child,
        Guid grandchild,
        Guid duplicateNameSibling,
        EntityReference deepShortcut,
        CancellationToken ct)
    {
        // Move subfolder (with its own descendant and shortcut) between folders; duplicate sibling name is allowed.
        (await folders.MoveAsync(ada, child, rootB, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, rootA, ct))!.Folders.Should().BeEmpty();
        var underRootB = (await folders.ListAsync(ada, rootB, ct))!.Folders;
        underRootB.Select(static f => f.FolderId).Should().BeEquivalentTo([duplicateNameSibling, child]);
        underRootB.Single(f => f.FolderId == child).ParentFolderId.Should().Be(rootB);
        (await folders.ListAsync(ada, child, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(grandchild);
        (await folders.ListAsync(ada, grandchild, ct))!.Items.Should().ContainSingle().Which.Entity.Should().Be(deepShortcut);

        // Idempotent move to current parent succeeds without altering hierarchy.
        (await folders.MoveAsync(ada, child, rootB, ct)).Should().Be(UserDataStatus.Success);
        ((await folders.ListAsync(ada, child, ct))?.Folder?.ParentFolderId).Should().Be(rootB);

        // Move deeper subfolder across branches directly into rootA, then back under child.
        (await folders.MoveAsync(ada, grandchild, rootA, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, child, ct))!.Folders.Should().BeEmpty();
        (await folders.ListAsync(ada, rootA, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(grandchild);
        (await folders.ListAsync(ada, grandchild, ct))!.Items.Should().ContainSingle().Which.Entity.Should().Be(deepShortcut);
        (await folders.MoveAsync(ada, grandchild, child, ct)).Should().Be(UserDataStatus.Success);

        // Move subfolder to virtual root (parentFolderId: null); subtree and shortcuts stay intact.
        (await folders.MoveAsync(ada, child, parentFolderId: null, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, rootB, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(duplicateNameSibling);
        var rootFolders = (await folders.ListAsync(ada, folderId: null, ct))!.Folders;
        rootFolders.Select(static f => f.FolderId).Should().BeEquivalentTo([rootA, rootB, child]);
        rootFolders.Single(f => f.FolderId == child).ParentFolderId.Should().BeNull();
        (await folders.ListAsync(ada, child, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(grandchild);
        (await folders.ListAsync(ada, grandchild, ct))!.Items.Should().ContainSingle().Which.Entity.Should().Be(deepShortcut);

        // Idempotent move to root when already at root succeeds.
        (await folders.MoveAsync(ada, child, parentFolderId: null, ct)).Should().Be(UserDataStatus.Success);

        // Restore rootA -> child -> grandchild hierarchy and verify cycle checks at all depths.
        (await folders.MoveAsync(ada, child, rootA, ct)).Should().Be(UserDataStatus.Success);
        (await folders.MoveAsync(ada, rootA, rootA, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.MoveAsync(ada, rootA, child, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.MoveAsync(ada, rootA, grandchild, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.MoveAsync(ada, child, grandchild, ct)).Should().Be(UserDataStatus.Conflict);
        ((await folders.ListAsync(ada, rootA, ct))?.Folder?.ParentFolderId).Should().BeNull();
        ((await folders.ListAsync(ada, child, ct))?.Folder?.ParentFolderId).Should().Be(rootA);
        ((await folders.ListAsync(ada, grandchild, ct))?.Folder?.ParentFolderId).Should().Be(child);

        // Concurrent opposing moves cannot create a 2-node cycle.
        var moves = await Task.WhenAll(
            Task.Run(() => folders.MoveAsync(ada, rootA, rootB, ct), ct),
            Task.Run(() => folders.MoveAsync(ada, rootB, rootA, ct), ct));
        moves.Should().ContainSingle(s => s == UserDataStatus.Success);
        moves.Should().ContainSingle(s => s == UserDataStatus.Conflict);

        var parentA = (await folders.ListAsync(ada, rootA, ct))!.Folder!.ParentFolderId;
        var parentB = (await folders.ListAsync(ada, rootB, ct))!.Folder!.ParentFolderId;
        ((parentA == rootB && parentB is null) ^ (parentB == rootA && parentA is null)).Should().BeTrue();
        (await folders.ListAsync(ada, folderId: null, ct))!.Folders.Should().ContainSingle();

        (await folders.DeleteAsync(ada, duplicateNameSibling, ct)).Should().Be(UserDataStatus.Success);
    }

    private static async Task ExerciseShortcutsAndClearAsync(
        IUserFolderStore<Guid> folders,
        Guid ada,
        Guid child,
        Guid grandchild,
        CancellationToken ct)
    {
        (await folders.LinkAsync(ada, child, new EntityReference("note", "Transient"), ct)).Should().Be(UserDataStatus.Success);
        (await folders.ClearItemsAsync(ada, child, ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, child, ct))!.Items.Should().BeEmpty();
        (await folders.ListAsync(ada, child, ct))!.Folders.Should().ContainSingle().Which.FolderId.Should().Be(grandchild);

        (await folders.LinkAsync(ada, grandchild, new EntityReference("note", "Alpha"), ct)).Should().Be(UserDataStatus.Success);
        (await folders.LinkAsync(ada, grandchild, new EntityReference("note", "alpha"), ct)).Should().Be(UserDataStatus.Success);
        (await folders.LinkAsync(ada, grandchild, new EntityReference("Note", "alpha"), ct)).Should().Be(UserDataStatus.Success);
        (await folders.LinkAsync(ada, grandchild, new EntityReference("note", "Alpha"), ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.DeleteAsync(ada, grandchild, ct)).Should().Be(UserDataStatus.Conflict);
        (await folders.ListAsync(ada, grandchild, ct))!.Items.Count.Should().Be(4);
        (await folders.UnlinkAsync(ada, grandchild, new EntityReference("Note", "alpha"), ct)).Should().Be(UserDataStatus.Success);
        (await folders.UnlinkAsync(ada, grandchild, new EntityReference("Note", "alpha"), ct)).Should().Be(UserDataStatus.Success);
        (await folders.ListAsync(ada, grandchild, ct))!.Items.Count.Should().Be(3);
    }

    private static async Task SetUpCustomSqliteAsync(string connectionString, UserDataStoreOptions options, Guid ada, CancellationToken ct)
    {
        await using var setup = new SqliteConnection(connectionString);
        await setup.OpenAsync(ct);
        await setup.ExecuteAsync(new CommandDefinition(
            "CREATE TABLE app_users (Id TEXT NOT NULL PRIMARY KEY); INSERT INTO app_users VALUES (@Id);",
            new { Id = ada.ToString("D") },
            cancellationToken: ct));
        await SqliteUserDataSchema.ApplyProfilesAsync(setup, options, ct);
        await SqliteUserDataSchema.ApplyProfilesAsync(setup, options, ct);
        await SqliteUserDataSchema.ApplyFoldersAsync(setup, options, ct);
        await SqliteUserDataSchema.ApplyFoldersAsync(setup, options, ct);
    }

    private static ServiceProvider BuildCustomSqliteServices(string connectionString, UserDataStoreOptions options)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IIdentityDbConnectionProvider<SqliteConnection>>(new SqliteProvider(connectionString));
        services.AddSqliteUserProfiles<Guid, SampleProfile>(
            static p => !string.IsNullOrWhiteSpace(p.DisplayName),
            configure: o =>
            {
                o.IdentityUsersTableName = options.IdentityUsersTableName;
                o.ProfilesTableName = options.ProfilesTableName;
            });
        services.AddSqliteUserFolders<Guid>(o =>
        {
            o.IdentityUsersTableName = options.IdentityUsersTableName;
            o.FoldersTableName = options.FoldersTableName;
            o.FolderItemsTableName = options.FolderItemsTableName;
        });
        services.AddSingleton<IFolderEntityResolver<Guid>>(new CaseSensitiveResolver("note"));
        services.AddSingleton<IFolderEntityResolver<Guid>>(new CaseSensitiveResolver("Note"));
        return services.BuildServiceProvider();
    }

    private static IReadOnlyList<string> BuildProfilesStatements(string provider) => provider switch
    {
        "Sqlite" => SqliteUserDataSchema.BuildProfilesStatements(),
        "PostgreSql" => PostgreSqlUserDataSchema.BuildProfilesStatements(),
        "MySql" => MySqlUserDataSchema.BuildProfilesStatements(),
        "MySqlConnector" => MySqlConnectorUserDataSchema.BuildProfilesStatements(),
        "Oracle" => OracleUserDataSchema.BuildProfilesStatements(),
        _ => throw new ArgumentOutOfRangeException(nameof(provider)),
    };

    private static IReadOnlyList<string> BuildFoldersStatements(string provider) => provider switch
    {
        "Sqlite" => SqliteUserDataSchema.BuildFoldersStatements(),
        "PostgreSql" => PostgreSqlUserDataSchema.BuildFoldersStatements(),
        "MySql" => MySqlUserDataSchema.BuildFoldersStatements(),
        "MySqlConnector" => MySqlConnectorUserDataSchema.BuildFoldersStatements(),
        "Oracle" => OracleUserDataSchema.BuildFoldersStatements(),
        _ => throw new ArgumentOutOfRangeException(nameof(provider)),
    };

    private static async Task<string> ReadNormalizedScriptAsync(string resourceName, CancellationToken ct)
    {
        await using var stream = typeof(UserDataStoreTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded script {resourceName}.");
        using var reader = new StreamReader(stream);
        var lines = (await reader.ReadToEndAsync(ct)).ReplaceLineEndings("\n").Split('\n');
        var body = string.Join('\n', lines.SkipWhile(static line => line.StartsWith("--", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(line)));
        return body.Trim();
    }

    private static string FormatExpectedScript(string dialect, IReadOnlyList<string> statements)
    {
        var oracle = string.Equals(dialect, "Oracle", StringComparison.Ordinal);
        return string.Join(
            "\n\n",
            statements.Select(statement =>
                statement.ReplaceLineEndings("\n") + (oracle ? "\n/" : ";")));
    }

    private static Task SeedUsersAndApplySchemaAsync(
        string provider,
        TestDatabase database,
        Guid ada,
        Guid grace,
        CancellationToken ct) =>
        provider switch
        {
            "Sqlite" => SeedSqliteUsersAsync(database.ConnectionString, ada, grace, ct),
            "PostgreSql" => SeedPostgreSqlUsersAsync(database.ConnectionString, ada, grace, ct),
            "MySql" => SeedMySqlUsersAsync(database.ConnectionString, ada, grace, ct),
            "MySqlConnector" => SeedMySqlConnectorUsersAsync(database.ConnectionString, ada, grace, ct),
            "Oracle" => SeedOracleUsersAsync(database.ConnectionString, ada, grace, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(provider)),
        };

    private static async Task SeedSqliteUsersAsync(string connectionString, Guid ada, Guid grace, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(connectionString);
        await conn.OpenAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "CREATE TABLE aspnetusers (Id TEXT NOT NULL PRIMARY KEY); INSERT INTO aspnetusers VALUES (@Ada), (@Grace);",
            new { Ada = ada.ToString("D"), Grace = grace.ToString("D") },
            cancellationToken: ct));
        await SqliteUserDataSchema.ApplyProfilesAsync(conn, ct);
        await SqliteUserDataSchema.ApplyProfilesAsync(conn, ct);
        await SqliteUserDataSchema.ApplyFoldersAsync(conn, ct);
        await SqliteUserDataSchema.ApplyFoldersAsync(conn, ct);
    }

    private static async Task SeedPostgreSqlUsersAsync(string connectionString, Guid ada, Guid grace, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "CREATE TABLE public.aspnetusers (Id UUID NOT NULL PRIMARY KEY); INSERT INTO public.aspnetusers VALUES (@Ada), (@Grace);",
            new { Ada = ada, Grace = grace },
            cancellationToken: ct));
        await PostgreSqlUserDataSchema.ApplyProfilesAsync<Guid>(conn, cancellationToken: ct);
        await PostgreSqlUserDataSchema.ApplyProfilesAsync<Guid>(conn, cancellationToken: ct);
        await PostgreSqlUserDataSchema.ApplyFoldersAsync<Guid>(conn, cancellationToken: ct);
        await PostgreSqlUserDataSchema.ApplyFoldersAsync<Guid>(conn, cancellationToken: ct);
    }

    private static async Task SeedMySqlUsersAsync(string connectionString, Guid ada, Guid grace, CancellationToken ct)
    {
        await using var conn = new global::MySql.Data.MySqlClient.MySqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "CREATE TABLE aspnetusers (Id CHAR(36) NOT NULL PRIMARY KEY) ENGINE=InnoDB; INSERT INTO aspnetusers VALUES (@Ada), (@Grace);",
            new { Ada = ada.ToString("D"), Grace = grace.ToString("D") },
            cancellationToken: ct));
        await MySqlUserDataSchema.ApplyProfilesAsync<Guid>(conn, cancellationToken: ct);
        await MySqlUserDataSchema.ApplyProfilesAsync<Guid>(conn, cancellationToken: ct);
        await MySqlUserDataSchema.ApplyFoldersAsync<Guid>(conn, cancellationToken: ct);
        await MySqlUserDataSchema.ApplyFoldersAsync<Guid>(conn, cancellationToken: ct);
    }

    private static async Task SeedMySqlConnectorUsersAsync(string connectionString, Guid ada, Guid grace, CancellationToken ct)
    {
        await using var conn = new global::MySqlConnector.MySqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "CREATE TABLE aspnetusers (Id CHAR(36) NOT NULL PRIMARY KEY) ENGINE=InnoDB; INSERT INTO aspnetusers VALUES (@Ada), (@Grace);",
            new { Ada = ada.ToString("D"), Grace = grace.ToString("D") },
            cancellationToken: ct));
        await MySqlConnectorUserDataSchema.ApplyProfilesAsync<Guid>(conn, cancellationToken: ct);
        await MySqlConnectorUserDataSchema.ApplyProfilesAsync<Guid>(conn, cancellationToken: ct);
        await MySqlConnectorUserDataSchema.ApplyFoldersAsync<Guid>(conn, cancellationToken: ct);
        await MySqlConnectorUserDataSchema.ApplyFoldersAsync<Guid>(conn, cancellationToken: ct);
    }

    private static async Task SeedOracleUsersAsync(string connectionString, Guid ada, Guid grace, CancellationToken ct)
    {
        await using var conn = new OracleConnection(connectionString);
        await conn.OpenAsync(ct);
        await ExecuteOracleAsync(conn, "CREATE TABLE ASPNETUSERS (Id RAW(16) NOT NULL PRIMARY KEY)", ct);
        await ExecuteOracleAsync(conn, $"INSERT INTO ASPNETUSERS (Id) VALUES (HEXTORAW('{Convert.ToHexString(ada.ToByteArray())}'))", ct);
        await ExecuteOracleAsync(conn, $"INSERT INTO ASPNETUSERS (Id) VALUES (HEXTORAW('{Convert.ToHexString(grace.ToByteArray())}'))", ct);
        await OracleUserDataSchema.ApplyProfilesAsync<Guid>(conn, cancellationToken: ct);
        await OracleUserDataSchema.ApplyProfilesAsync<Guid>(conn, cancellationToken: ct);
        await OracleUserDataSchema.ApplyFoldersAsync<Guid>(conn, cancellationToken: ct);
        await OracleUserDataSchema.ApplyFoldersAsync<Guid>(conn, cancellationToken: ct);
    }

    private static async Task DeleteUserAsync(string provider, TestDatabase database, Guid userId, CancellationToken ct)
    {
        switch (provider)
        {
            case "Sqlite":
            {
                await using var conn = new SqliteConnection(database.ConnectionString);
                await conn.OpenAsync(ct);
                await conn.ExecuteAsync(new CommandDefinition("PRAGMA foreign_keys = ON;", cancellationToken: ct));
                await conn.ExecuteAsync(new CommandDefinition("DELETE FROM aspnetusers WHERE Id = @Id", new { Id = userId.ToString("D") }, cancellationToken: ct));
                break;
            }

            case "PostgreSql":
            {
                await using var conn = new NpgsqlConnection(database.ConnectionString);
                await conn.OpenAsync(ct);
                await conn.ExecuteAsync(new CommandDefinition("DELETE FROM public.aspnetusers WHERE Id = @Id", new { Id = userId }, cancellationToken: ct));
                break;
            }

            case "MySql":
            {
                await using var conn = new global::MySql.Data.MySqlClient.MySqlConnection(database.ConnectionString);
                await conn.OpenAsync(ct);
                await conn.ExecuteAsync(new CommandDefinition("DELETE FROM aspnetusers WHERE Id = @Id", new { Id = userId.ToString("D") }, cancellationToken: ct));
                break;
            }

            case "MySqlConnector":
            {
                await using var conn = new global::MySqlConnector.MySqlConnection(database.ConnectionString);
                await conn.OpenAsync(ct);
                await conn.ExecuteAsync(new CommandDefinition("DELETE FROM aspnetusers WHERE Id = @Id", new { Id = userId.ToString("D") }, cancellationToken: ct));
                break;
            }

            case "Oracle":
            {
                await using var conn = new OracleConnection(database.ConnectionString);
                await conn.OpenAsync(ct);
                await ExecuteOracleAsync(conn, $"DELETE FROM ASPNETUSERS WHERE Id = HEXTORAW('{Convert.ToHexString(userId.ToByteArray())}')", ct);
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(provider));
        }
    }

    private static async Task VerifyNativeJsonEnforcementAsync(string provider, TestDatabase database, Guid grace, CancellationToken ct)
    {
        var rev = Guid.NewGuid().ToString("D");
        await using DbConnection conn = provider switch
        {
            "Sqlite" => new SqliteConnection(database.ConnectionString),
            "PostgreSql" => new NpgsqlConnection(database.ConnectionString),
            "MySql" => new global::MySql.Data.MySqlClient.MySqlConnection(database.ConnectionString),
            "MySqlConnector" => new global::MySqlConnector.MySqlConnection(database.ConnectionString),
            "Oracle" => new OracleConnection(database.ConnectionString),
            _ => throw new ArgumentOutOfRangeException(nameof(provider)),
        };
        await conn.OpenAsync(ct);

        var (typeSql, expectedType) = provider switch
        {
            "PostgreSql" => ("SELECT data_type FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'identity_user_profiles' AND column_name = 'profilejson'", "jsonb"),
            "MySql" or "MySqlConnector" => ("SELECT DATA_TYPE FROM information_schema.columns WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'identity_user_profiles' AND COLUMN_NAME = 'ProfileJson'", "json"),
            "Oracle" => ("SELECT DATA_TYPE FROM USER_TAB_COLUMNS WHERE TABLE_NAME = 'IDENTITY_USER_PROFILES' AND COLUMN_NAME = 'PROFILEJSON'", "JSON"),
            _ => ((string?)null, (string?)null),
        };
        if (typeSql is not null)
        {
            var actualType = await conn.ExecuteScalarAsync<string>(new CommandDefinition(typeSql, cancellationToken: ct));
            actualType.Should().BeEquivalentTo(expectedType);
        }

        if (conn is OracleConnection oracleConn)
        {
            await FluentActions.Awaiting(() => ExecuteOracleAsync(
                oracleConn,
                $"INSERT INTO \"IDENTITY_USER_PROFILES\" (UserId, ProfileJson, SchemaVersion, Revision, UpdatedAt) VALUES (HEXTORAW('{Convert.ToHexString(grace.ToByteArray())}'), JSON('not-json'), 1, '{rev}', 1)",
                ct)).Should().ThrowAsync<DbException>();
            return;
        }

        var (insertSql, idParam) = provider switch
        {
            "PostgreSql" => ("INSERT INTO \"public\".\"identity_user_profiles\" (UserId, ProfileJson, SchemaVersion, Revision, UpdatedAt) VALUES (@Id, 'not-json'::jsonb, 1, @Rev, 1)", (object)grace),
            "MySql" or "MySqlConnector" => ("INSERT INTO `identity_user_profiles` (UserId, ProfileJson, SchemaVersion, Revision, UpdatedAt) VALUES (@Id, 'not-json', 1, @Rev, 1)", (object)grace.ToString("D")),
            _ => ("INSERT INTO identity_user_profiles (UserId, ProfileJson, SchemaVersion, Revision, UpdatedAt) VALUES (@Id, 'not-json', 1, @Rev, 1)", (object)grace.ToString("D")),
        };
        await FluentActions.Awaiting(() => conn.ExecuteAsync(new CommandDefinition(
            insertSql,
            new { Id = idParam, Rev = rev },
            cancellationToken: ct))).Should().ThrowAsync<DbException>();
    }

    private static async Task ExecuteOracleAsync(OracleConnection connection, string sql, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
#pragma warning disable CA2100, SCS0002 // Test-only DDL/DML with GUID bytes.
        cmd.CommandText = sql;
#pragma warning restore CA2100, SCS0002
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static ServiceProvider BuildUserDataServices(
        string provider,
        TestDatabase database,
        IEnumerable<IFolderEntityResolver<Guid>> resolvers)
    {
        var services = new ServiceCollection();
        foreach (var resolver in resolvers)
        {
            services.AddSingleton(resolver);
        }

        switch (provider)
        {
            case "Sqlite":
                services.AddSingleton<IIdentityDbConnectionProvider<SqliteConnection>>(new SqliteProvider(database.ConnectionString));
                services.AddSqliteUserProfiles<Guid, SampleProfile>(static p => !string.IsNullOrWhiteSpace(p.DisplayName));
                services.AddSqliteUserFolders<Guid>();
                break;
            case "PostgreSql":
                services.AddSingleton<IIdentityDbConnectionProvider<NpgsqlConnection>>(new NpgsqlProvider(database.ConnectionString));
                services.AddPostgreSqlUserProfiles<Guid, SampleProfile>(static p => !string.IsNullOrWhiteSpace(p.DisplayName));
                services.AddPostgreSqlUserFolders<Guid>();
                break;
            case "MySql":
                services.AddSingleton<IIdentityDbConnectionProvider<global::MySql.Data.MySqlClient.MySqlConnection>>(new MySqlProvider(database.ConnectionString));
                services.AddMySqlUserProfiles<Guid, SampleProfile>(static p => !string.IsNullOrWhiteSpace(p.DisplayName));
                services.AddMySqlUserFolders<Guid>();
                break;
            case "MySqlConnector":
                services.AddSingleton<IIdentityDbConnectionProvider<global::MySqlConnector.MySqlConnection>>(new MySqlConnectorProvider(database.ConnectionString));
                services.AddMySqlConnectorUserProfiles<Guid, SampleProfile>(static p => !string.IsNullOrWhiteSpace(p.DisplayName));
                services.AddMySqlConnectorUserFolders<Guid>();
                break;
            case "Oracle":
                services.AddSingleton<IIdentityDbConnectionProvider<OracleConnection>>(new OracleProvider(database.ConnectionString));
                services.AddOracleUserProfiles<Guid, SampleProfile>(static p => !string.IsNullOrWhiteSpace(p.DisplayName));
                services.AddOracleUserFolders<Guid>();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(provider));
        }

        return services.BuildServiceProvider();
    }

    private sealed record SampleProfile(string DisplayName);

    private sealed class CaseSensitiveResolver(string entityKind) : IFolderEntityResolver<Guid>
    {
        public string EntityKind { get; } = entityKind;

        public ValueTask<bool> CanReadAsync(Guid ownerId, string entityKey, CancellationToken cancellationToken) =>
            ValueTask.FromResult(!string.IsNullOrWhiteSpace(entityKey));
    }

    private sealed class SqliteProvider(string connectionString) : IIdentityDbConnectionProvider<SqliteConnection>
    {
        public SqliteConnection Provide() => new(connectionString);
    }

    private sealed class NpgsqlProvider(string connectionString) : IIdentityDbConnectionProvider<NpgsqlConnection>
    {
        public NpgsqlConnection Provide() => new(connectionString);
    }

    private sealed class MySqlProvider(string connectionString) : IIdentityDbConnectionProvider<global::MySql.Data.MySqlClient.MySqlConnection>
    {
        public global::MySql.Data.MySqlClient.MySqlConnection Provide() => new(connectionString);
    }

    private sealed class MySqlConnectorProvider(string connectionString) : IIdentityDbConnectionProvider<global::MySqlConnector.MySqlConnection>
    {
        public global::MySqlConnector.MySqlConnection Provide() => new(connectionString);
    }

    private sealed class OracleProvider(string connectionString) : IIdentityDbConnectionProvider<OracleConnection>
    {
        public OracleConnection Provide() => new(connectionString);
    }
}
