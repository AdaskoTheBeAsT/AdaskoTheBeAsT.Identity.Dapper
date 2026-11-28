using System;
using System.Threading;
using System.Threading.Tasks;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public interface IUserProfileStore<TKey, TProfile>
    where TKey : notnull
    where TProfile : class
{
    Task<UserProfile<TProfile>?> GetAsync(TKey userId, CancellationToken cancellationToken = default);

    // A null expected revision creates a profile only if one does not already exist.
    Task<ProfileSaveResult<TProfile>> SaveAsync(
        TKey userId,
        TProfile profile,
        Guid? expectedRevision,
        CancellationToken cancellationToken = default);
}
