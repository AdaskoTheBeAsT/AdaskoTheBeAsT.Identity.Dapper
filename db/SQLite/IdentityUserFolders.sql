CREATE TABLE IF NOT EXISTS identity_user_folders (
    OwnerUserId    NOT NULL REFERENCES aspnetusers(Id) ON DELETE CASCADE,
    FolderId       TEXT NOT NULL,
    ParentFolderId TEXT NULL,
    Name           TEXT NOT NULL,
    PRIMARY KEY (OwnerUserId, FolderId),
    FOREIGN KEY (OwnerUserId, ParentFolderId) REFERENCES identity_user_folders(OwnerUserId, FolderId),
    CHECK (ParentFolderId IS NULL OR ParentFolderId <> FolderId)
);

CREATE INDEX IF NOT EXISTS ix_identity_user_folders_parent
    ON identity_user_folders(OwnerUserId, ParentFolderId);

CREATE TABLE IF NOT EXISTS identity_folder_items (
    OwnerUserId NOT NULL,
    FolderId    TEXT NOT NULL,
    EntityKind  TEXT NOT NULL,
    EntityKey   TEXT NOT NULL,
    AddedAt     INTEGER NOT NULL,
    PRIMARY KEY (OwnerUserId, FolderId, EntityKind, EntityKey),
    FOREIGN KEY (OwnerUserId, FolderId) REFERENCES identity_user_folders(OwnerUserId, FolderId) ON DELETE CASCADE
);
