using System;
using System.Threading;
using System.Threading.Tasks;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public interface IUserFolderStore<TKey>
    where TKey : notnull
{
    // A null folder ID refers to the virtual root, which contains folders but no shortcuts.
    Task<FolderContents?> ListAsync(TKey ownerId, Guid? folderId, CancellationToken cancellationToken = default);

    Task<FolderCreationResult> CreateAsync(
        TKey ownerId,
        Guid? parentFolderId,
        string name,
        CancellationToken cancellationToken = default);

    Task<UserDataStatus> RenameAsync(TKey ownerId, Guid folderId, string name, CancellationToken cancellationToken = default);

    Task<UserDataStatus> MoveAsync(TKey ownerId, Guid folderId, Guid? parentFolderId, CancellationToken cancellationToken = default);

    Task<UserDataStatus> DeleteAsync(TKey ownerId, Guid folderId, CancellationToken cancellationToken = default);

    Task<UserDataStatus> LinkAsync(TKey ownerId, Guid folderId, EntityReference entity, CancellationToken cancellationToken = default);

    Task<UserDataStatus> UnlinkAsync(TKey ownerId, Guid folderId, EntityReference entity, CancellationToken cancellationToken = default);

    Task<UserDataStatus> ClearItemsAsync(TKey ownerId, Guid folderId, CancellationToken cancellationToken = default);
}
