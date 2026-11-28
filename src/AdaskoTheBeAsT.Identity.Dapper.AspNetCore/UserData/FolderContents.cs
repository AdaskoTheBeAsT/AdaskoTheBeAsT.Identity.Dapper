using System.Collections.Generic;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

public sealed record FolderContents(UserFolder? Folder, IReadOnlyList<UserFolder> Folders, IReadOnlyList<FolderItem> Items);
