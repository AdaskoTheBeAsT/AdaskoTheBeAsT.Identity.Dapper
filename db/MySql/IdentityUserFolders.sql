-- Identity private folders and shortcut tables (default MySQL options, CHAR(36) GUID/string user keys).
-- Change CHAR(36) to INT, BIGINT, or your custom VARCHAR column type to match aspnetusers.Id.

CREATE TABLE IF NOT EXISTS `identity_user_folders` (
    OwnerUserId    CHAR(36) NOT NULL,
    FolderId       CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    ParentFolderId CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NULL,
    Name           VARCHAR(200) CHARACTER SET utf8mb4 NOT NULL,
    PRIMARY KEY (OwnerUserId, FolderId),
    INDEX `ix_identity_user_folders_parent` (OwnerUserId, ParentFolderId),
    CONSTRAINT `fk_identity_user_folders_user` FOREIGN KEY (OwnerUserId) REFERENCES `aspnetusers` (Id) ON DELETE CASCADE,
    CONSTRAINT `fk_identity_user_folders_parent` FOREIGN KEY (OwnerUserId, ParentFolderId) REFERENCES `identity_user_folders` (OwnerUserId, FolderId) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `identity_folder_items` (
    OwnerUserId CHAR(36) NOT NULL,
    FolderId    CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    EntityKind  VARCHAR(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    EntityKey   VARCHAR(256) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    AddedAt     BIGINT NOT NULL,
    PRIMARY KEY (OwnerUserId, FolderId, EntityKind, EntityKey),
    CONSTRAINT `fk_identity_folder_items_folder` FOREIGN KEY (OwnerUserId, FolderId) REFERENCES `identity_user_folders` (OwnerUserId, FolderId) ON DELETE CASCADE
) ENGINE=InnoDB;
