using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public abstract class UserFolderStoreBase<TKey> : IUserFolderStore<TKey>
    where TKey : notnull
{
    private readonly Dictionary<string, IFolderEntityResolver<TKey>> _resolvers;

    protected UserFolderStoreBase(IEnumerable<IFolderEntityResolver<TKey>> resolvers)
    {
        ArgumentNullException.ThrowIfNull(resolvers);
        _resolvers = resolvers.ToDictionary(static resolver => resolver.EntityKind, StringComparer.Ordinal);
    }

    public async Task<FolderContents?> ListAsync(
        TKey ownerId,
        Guid? folderId,
        CancellationToken cancellationToken = default)
    {
        var contents = await ReadContentsAsync(ownerId, folderId, cancellationToken).ConfigureAwait(false);
        if (contents is null || contents.Items.Count == 0)
        {
            return contents;
        }

        var visibleItems = new List<FolderItem>();
        foreach (var item in contents.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await CanReadAsync(ownerId, item.Entity, cancellationToken).ConfigureAwait(false))
            {
                visibleItems.Add(item);
            }
        }

        return contents with { Items = visibleItems };
    }

    public Task<FolderCreationResult> CreateAsync(
        TKey ownerId,
        Guid? parentFolderId,
        string name,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidFolderName(name))
        {
            return Task.FromResult(new FolderCreationResult(UserDataStatus.InvalidInput));
        }

        return CreateFolderAsync(ownerId, parentFolderId, Guid.NewGuid(), name.Trim(), cancellationToken);
    }

    public Task<UserDataStatus> RenameAsync(
        TKey ownerId,
        Guid folderId,
        string name,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsValidFolderName(name))
        {
            return Task.FromResult(UserDataStatus.InvalidInput);
        }

        return RenameFolderAsync(ownerId, folderId, name.Trim(), cancellationToken);
    }

    public abstract Task<UserDataStatus> MoveAsync(
        TKey ownerId,
        Guid folderId,
        Guid? parentFolderId,
        CancellationToken cancellationToken = default);

    public abstract Task<UserDataStatus> DeleteAsync(
        TKey ownerId,
        Guid folderId,
        CancellationToken cancellationToken = default);

    public async Task<UserDataStatus> LinkAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference entity,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidEntityReference(entity))
        {
            return UserDataStatus.InvalidInput;
        }

        if (!await CanReadAsync(ownerId, entity, cancellationToken).ConfigureAwait(false))
        {
            return UserDataStatus.NotFound;
        }

        return await LinkEntityAsync(
            ownerId,
            folderId,
            entity,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            cancellationToken).ConfigureAwait(false);
    }

    public Task<UserDataStatus> UnlinkAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference entity,
        CancellationToken cancellationToken = default) =>
        IsValidEntityReference(entity)
            ? RemoveItemsAsync(ownerId, folderId, entity, cancellationToken)
            : Task.FromResult(UserDataStatus.InvalidInput);

    public Task<UserDataStatus> ClearItemsAsync(
        TKey ownerId,
        Guid folderId,
        CancellationToken cancellationToken = default) =>
        RemoveItemsAsync(ownerId, folderId, entity: null, cancellationToken);

    protected ValueTask<bool> CanReadAsync(
        TKey ownerId,
        EntityReference entity,
        CancellationToken cancellationToken) =>
        _resolvers.TryGetValue(entity.EntityKind, out var resolver)
            ? resolver.CanReadAsync(ownerId, entity.EntityKey, cancellationToken)
            : ValueTask.FromResult(false);

    protected abstract Task<FolderContents?> ReadContentsAsync(
        TKey ownerId,
        Guid? folderId,
        CancellationToken cancellationToken);

    protected abstract Task<FolderCreationResult> CreateFolderAsync(
        TKey ownerId,
        Guid? parentFolderId,
        Guid folderId,
        string trimmedName,
        CancellationToken cancellationToken);

    protected abstract Task<UserDataStatus> RenameFolderAsync(
        TKey ownerId,
        Guid folderId,
        string trimmedName,
        CancellationToken cancellationToken);

    protected abstract Task<UserDataStatus> LinkEntityAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference entity,
        long addedAtUnixMs,
        CancellationToken cancellationToken);

    protected abstract Task<UserDataStatus> RemoveItemsAsync(
        TKey ownerId,
        Guid folderId,
        EntityReference? entity,
        CancellationToken cancellationToken);

    private static bool IsValidFolderName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 200 && !name.Contains('\0', StringComparison.Ordinal);

    private static bool IsValidEntityReference(EntityReference? entity) =>
        entity is not null
            && !string.IsNullOrWhiteSpace(entity.EntityKind)
            && entity.EntityKind.Length <= 64
            && !entity.EntityKind.Contains('\0', StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(entity.EntityKey)
            && entity.EntityKey.Length <= 256
            && !entity.EntityKey.Contains('\0', StringComparison.Ordinal);
}
