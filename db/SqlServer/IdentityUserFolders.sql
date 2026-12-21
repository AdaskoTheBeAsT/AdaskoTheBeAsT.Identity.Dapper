-- Identity private folders and shortcut tables (default SQL Server options, UNIQUEIDENTIFIER user keys).
-- Change UNIQUEIDENTIFIER to NVARCHAR(450), INT, or BIGINT to match [dbo].[AspNetUsers].[Id] for other key types.

IF OBJECT_ID(N'[dbo].[IdentityUserFolders]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[IdentityUserFolders] (
        [OwnerUserId]    UNIQUEIDENTIFIER NOT NULL
            CONSTRAINT [FK_IdentityUserFolders_AspNetUsers] FOREIGN KEY REFERENCES [dbo].[AspNetUsers]([Id]) ON DELETE CASCADE,
        [FolderId]       UNIQUEIDENTIFIER NOT NULL,
        [ParentFolderId] UNIQUEIDENTIFIER NULL,
        [Name]           NVARCHAR(200) NOT NULL,
        CONSTRAINT [PK_IdentityUserFolders] PRIMARY KEY NONCLUSTERED ([OwnerUserId], [FolderId]),
        CONSTRAINT [FK_IdentityUserFolders_Parent] FOREIGN KEY ([OwnerUserId], [ParentFolderId])
            REFERENCES [dbo].[IdentityUserFolders]([OwnerUserId], [FolderId]),
        CONSTRAINT [CK_IdentityUserFolders_NoSelfParent] CHECK ([ParentFolderId] IS NULL OR [ParentFolderId] <> [FolderId])
    );
    CREATE NONCLUSTERED INDEX [IX_IdentityUserFolders_Parent]
        ON [dbo].[IdentityUserFolders]([OwnerUserId] ASC, [ParentFolderId] ASC);
END;

IF OBJECT_ID(N'[dbo].[IdentityFolderItems]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[IdentityFolderItems] (
        [OwnerUserId] UNIQUEIDENTIFIER NOT NULL,
        [FolderId]    UNIQUEIDENTIFIER NOT NULL,
        [EntityKind]  NVARCHAR(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [EntityKey]   NVARCHAR(256) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [AddedAt]     BIGINT NOT NULL,
        CONSTRAINT [PK_IdentityFolderItems] PRIMARY KEY NONCLUSTERED ([OwnerUserId], [FolderId], [EntityKind], [EntityKey]),
        CONSTRAINT [FK_IdentityFolderItems_IdentityUserFolders] FOREIGN KEY ([OwnerUserId], [FolderId])
            REFERENCES [dbo].[IdentityUserFolders]([OwnerUserId], [FolderId]) ON DELETE CASCADE
    );
END;
