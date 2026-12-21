using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using AwesomeAssertions;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

public sealed partial class UserDataStoreHelperAndFolderBaseTests
{
    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_]*(\(\d+\))?\z", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SimpleColumnTypePattern { get; }

    [Fact]
    public void ResolveKeyTypeInfersSupportedTypesAndRejectsUnsupportedTypes()
    {
        UserDataStoreHelper.ResolveKeyType<Guid>().Should().Be(UserDataKeyType.Guid);
        UserDataStoreHelper.ResolveKeyType<string>().Should().Be(UserDataKeyType.String);
        UserDataStoreHelper.ResolveKeyType<int>().Should().Be(UserDataKeyType.Int32);
        UserDataStoreHelper.ResolveKeyType<long>().Should().Be(UserDataKeyType.Int64);

        var act = UserDataStoreHelper.ResolveKeyType<short>;
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void BuildOptionsConvertUserKeyAndNormalizeColumnTypeHandleAllEdgeCases()
    {
        UserDataStoreHelper.BuildOptions(configure: null).Should().BeNull();
        var options = UserDataStoreHelper.BuildOptions(o => o.SchemaName = "app");
        options.Should().NotBeNull();
        options.SchemaName.Should().Be("app");

        var id = Guid.NewGuid();
        UserDataStoreHelper.ConvertUserKey(id, converter: null).Should().Be(id);
        UserDataStoreHelper.ConvertUserKey(id, k => k.ToString()!).Should().Be(id.ToString());

        var nullConverterAct = () => UserDataStoreHelper.ConvertUserKey(id, _ => null!);
        nullConverterAct.Should().Throw<InvalidOperationException>();

        UserDataStoreHelper.NormalizeColumnType(value: null, SimpleColumnTypePattern, "UserIdColumnType").Should().BeNull();
        UserDataStoreHelper.NormalizeColumnType("  VARCHAR(64)  ", SimpleColumnTypePattern, "UserIdColumnType").Should().Be("VARCHAR(64)");

        var emptyAct = () => UserDataStoreHelper.NormalizeColumnType("   ", SimpleColumnTypePattern, "UserIdColumnType");
        emptyAct.Should().Throw<ArgumentException>();

        var tooLongAct = () => UserDataStoreHelper.NormalizeColumnType(new string('A', 129), SimpleColumnTypePattern, "UserIdColumnType");
        tooLongAct.Should().Throw<ArgumentException>();

        var invalidPatternAct = () => UserDataStoreHelper.NormalizeColumnType("INT; DROP TABLE", SimpleColumnTypePattern, "UserIdColumnType");
        invalidPatternAct.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task UserFolderStoreBaseEnforcesValidationAndVisibilityFilteringAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = Guid.NewGuid();
        var folderId = Guid.NewGuid();
        var allowed = new FolderItem(new EntityReference("doc", "ok"), DateTimeOffset.UtcNow);
        var denied = new FolderItem(new EntityReference("doc", "secret"), DateTimeOffset.UtcNow);
        var unknownKind = new FolderItem(new EntityReference("other", "x"), DateTimeOffset.UtcNow);
        var contents = new FolderContents(new UserFolder(folderId, ParentFolderId: null, "Root"), [], [allowed, denied, unknownKind]);

        var store = new StubUserFolderStore(
            [new StubFolderEntityResolver("doc", (_, key) => string.Equals(key, "ok", StringComparison.Ordinal))],
            contents);

        var listed = await store.ListAsync(owner, folderId, ct);
        listed.Should().NotBeNull();
        listed.Items.Should().ContainSingle().Which.Entity.EntityKey.Should().Be("ok");

        var nullStore = new StubUserFolderStore([], contentsToReturn: null);
        (await nullStore.ListAsync(owner, folderId, ct)).Should().BeNull();

        (await store.CreateAsync(owner, parentFolderId: null, " ", ct)).Status.Should().Be(UserDataStatus.InvalidInput);
        (await store.CreateAsync(owner, parentFolderId: null, new string('a', 201), ct)).Status.Should().Be(UserDataStatus.InvalidInput);
        (await store.CreateAsync(owner, parentFolderId: null, "bad\0name", ct)).Status.Should().Be(UserDataStatus.InvalidInput);
        (await store.CreateAsync(owner, parentFolderId: null, "  Trimmed  ", ct)).Status.Should().Be(UserDataStatus.Success);
        store.LastCreatedName.Should().Be("Trimmed");

        (await store.RenameAsync(owner, folderId, " ", ct)).Should().Be(UserDataStatus.InvalidInput);
        (await store.RenameAsync(owner, folderId, "  Renamed  ", ct)).Should().Be(UserDataStatus.Success);
        store.LastRenamedName.Should().Be("Renamed");

        (await store.LinkAsync(owner, folderId, null!, ct)).Should().Be(UserDataStatus.InvalidInput);
        (await store.LinkAsync(owner, folderId, new EntityReference(" ", "ok"), ct)).Should().Be(UserDataStatus.InvalidInput);
        (await store.LinkAsync(owner, folderId, new EntityReference(new string('k', 65), "ok"), ct)).Should().Be(UserDataStatus.InvalidInput);
        (await store.LinkAsync(owner, folderId, new EntityReference("a\0b", "ok"), ct)).Should().Be(UserDataStatus.InvalidInput);
        (await store.LinkAsync(owner, folderId, new EntityReference("doc", " "), ct)).Should().Be(UserDataStatus.InvalidInput);
        (await store.LinkAsync(owner, folderId, new EntityReference("doc", new string('k', 257)), ct)).Should().Be(UserDataStatus.InvalidInput);
        (await store.LinkAsync(owner, folderId, new EntityReference("doc", "a\0b"), ct)).Should().Be(UserDataStatus.InvalidInput);
        (await store.LinkAsync(owner, folderId, new EntityReference("doc", "secret"), ct)).Should().Be(UserDataStatus.NotFound);
        (await store.LinkAsync(owner, folderId, new EntityReference("other", "x"), ct)).Should().Be(UserDataStatus.NotFound);
        (await store.LinkAsync(owner, folderId, new EntityReference("doc", "ok"), ct)).Should().Be(UserDataStatus.Success);
        store.LastLinkedEntity.Should().Be(new EntityReference("doc", "ok"));

        (await store.UnlinkAsync(owner, folderId, new EntityReference(" ", "ok"), ct)).Should().Be(UserDataStatus.InvalidInput);
        (await store.UnlinkAsync(owner, folderId, new EntityReference("doc", "ok"), ct)).Should().Be(UserDataStatus.Success);
        store.LastRemovedEntity.Should().Be(new EntityReference("doc", "ok"));

        (await store.ClearItemsAsync(owner, folderId, ct)).Should().Be(UserDataStatus.Success);
        store.RemoveCalled.Should().BeTrue();
        store.LastRemovedEntity.Should().BeNull();
    }
}
