-- Identity user profiles table (SQL Server 2025+ native JSON column, default options, UNIQUEIDENTIFIER user keys).
-- Change UNIQUEIDENTIFIER to NVARCHAR(450), INT, or BIGINT to match [dbo].[AspNetUsers].[Id] for other key types.

IF OBJECT_ID(N'[dbo].[IdentityUserProfiles]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[IdentityUserProfiles] (
        [UserId]        UNIQUEIDENTIFIER NOT NULL
            CONSTRAINT [PK_IdentityUserProfiles] PRIMARY KEY CLUSTERED
            CONSTRAINT [FK_IdentityUserProfiles_AspNetUsers] FOREIGN KEY REFERENCES [dbo].[AspNetUsers]([Id]) ON DELETE CASCADE,
        [ProfileJson]   JSON NOT NULL,
        [SchemaVersion] INT NOT NULL
            CONSTRAINT [CK_IdentityUserProfiles_SchemaVersion] CHECK ([SchemaVersion] > 0),
        [Revision]      UNIQUEIDENTIFIER NOT NULL,
        [UpdatedAt]     BIGINT NOT NULL
    );
END;
