using System;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public sealed record FolderCreationResult(UserDataStatus Status, Guid? FolderId = null);
