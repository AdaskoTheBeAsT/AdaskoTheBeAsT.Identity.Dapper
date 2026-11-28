using System;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public sealed record UserFolder(Guid FolderId, Guid? ParentFolderId, string Name);
