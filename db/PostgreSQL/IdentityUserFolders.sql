-- Identity private folders and shortcut tables (default PostgreSQL options, UUID user keys).
-- Change UUID to VARCHAR(450), INTEGER, or BIGINT to match aspnetusers.Id for other key types.

CREATE TABLE IF NOT EXISTS "public"."identity_user_folders" (
    OwnerUserId    UUID NOT NULL REFERENCES "public"."aspnetusers" (Id) ON DELETE CASCADE,
    FolderId       VARCHAR(36) NOT NULL,
    ParentFolderId VARCHAR(36) NULL,
    Name           VARCHAR(200) NOT NULL,
    PRIMARY KEY (OwnerUserId, FolderId),
    FOREIGN KEY (OwnerUserId, ParentFolderId) REFERENCES "public"."identity_user_folders" (OwnerUserId, FolderId),
    CHECK (ParentFolderId IS NULL OR ParentFolderId <> FolderId)
);

CREATE INDEX IF NOT EXISTS "ix_identity_user_folders_parent" ON "public"."identity_user_folders" (OwnerUserId, ParentFolderId);

CREATE TABLE IF NOT EXISTS "public"."identity_folder_items" (
    OwnerUserId UUID NOT NULL,
    FolderId    VARCHAR(36) NOT NULL,
    EntityKind  VARCHAR(64) NOT NULL,
    EntityKey   VARCHAR(256) NOT NULL,
    AddedAt     BIGINT NOT NULL,
    PRIMARY KEY (OwnerUserId, FolderId, EntityKind, EntityKey),
    FOREIGN KEY (OwnerUserId, FolderId) REFERENCES "public"."identity_user_folders" (OwnerUserId, FolderId) ON DELETE CASCADE
);
