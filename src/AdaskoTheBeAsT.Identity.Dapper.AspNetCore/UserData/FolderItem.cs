using System;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public sealed record FolderItem(EntityReference Entity, DateTimeOffset AddedAt);
