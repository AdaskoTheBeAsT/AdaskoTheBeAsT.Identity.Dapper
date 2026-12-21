using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubUserFolderStore(
    IEnumerable<IFolderEntityResolver<Guid>> resolvers,
    FolderContents? contentsToReturn = null)
    : UserFolderStoreBase<Guid>(resolvers)
{
    public string? LastCreatedName { get; private set; }

    public string? LastRenamedName { get; private set; }

    public EntityReference? LastLinkedEntity { get; private set; }

    public EntityReference? LastRemovedEntity { get; private set; }

    public bool RemoveCalled { get; private set; }

    public override Task<UserDataStatus> MoveAsync(
        Guid ownerId,
        Guid folderId,
        Guid? parentFolderId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(UserDataStatus.Success);

    public override Task<UserDataStatus> DeleteAsync(
        Guid ownerId,
        Guid folderId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(UserDataStatus.Success);

    protected override Task<FolderContents?> ReadContentsAsync(
        Guid ownerId,
        Guid? folderId,
        CancellationToken cancellationToken) =>
        Task.FromResult(contentsToReturn);

    protected override Task<FolderCreationResult> CreateFolderAsync(
        Guid ownerId,
        Guid? parentFolderId,
        Guid folderId,
        string trimmedName,
        CancellationToken cancellationToken)
    {
        LastCreatedName = trimmedName;
        return Task.FromResult(new FolderCreationResult(UserDataStatus.Success, folderId));
    }

    protected override Task<UserDataStatus> RenameFolderAsync(
        Guid ownerId,
        Guid folderId,
        string trimmedName,
        CancellationToken cancellationToken)
    {
        LastRenamedName = trimmedName;
        return Task.FromResult(UserDataStatus.Success);
    }

    protected override Task<UserDataStatus> LinkEntityAsync(
        Guid ownerId,
        Guid folderId,
        EntityReference entity,
        long addedAtUnixMs,
        CancellationToken cancellationToken)
    {
        LastLinkedEntity = entity;
        return Task.FromResult(UserDataStatus.Success);
    }

    protected override Task<UserDataStatus> RemoveItemsAsync(
        Guid ownerId,
        Guid folderId,
        EntityReference? entity,
        CancellationToken cancellationToken)
    {
        RemoveCalled = true;
        LastRemovedEntity = entity;
        return Task.FromResult(UserDataStatus.Success);
    }
}
