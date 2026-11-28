using System;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public sealed record UserProfile<TProfile>(
    TProfile Profile,
    int SchemaVersion,
    Guid Revision,
    DateTimeOffset UpdatedAt)
    where TProfile : class;
