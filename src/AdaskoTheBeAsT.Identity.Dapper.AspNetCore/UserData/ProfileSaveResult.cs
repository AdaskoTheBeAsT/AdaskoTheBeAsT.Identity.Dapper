namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public sealed record ProfileSaveResult<TProfile>(UserDataStatus Status, UserProfile<TProfile>? Profile = null)
    where TProfile : class;
