using System.Threading;
using System.Threading.Tasks;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public interface IFolderEntityResolver<in TKey>
    where TKey : notnull
{
    string EntityKind { get; }

    // Return false both when the entity no longer exists and when the owner cannot read it.
    ValueTask<bool> CanReadAsync(TKey ownerId, string entityKey, CancellationToken cancellationToken);
}
