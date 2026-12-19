CREATE TABLE [dbo].[IdentityJwtOpaqueAccessTokens] (
    [Id]                    UNIQUEIDENTIFIER   NOT NULL,
    [TokenHash]             VARCHAR (128)      NOT NULL,
    [HashKeyId]             NVARCHAR (128)     NOT NULL,
    [JwtId]                 NVARCHAR (64)      NOT NULL,
    [SessionId]             NVARCHAR (64)      NOT NULL,
    [UserId]                NVARCHAR (450)     NOT NULL,
    [Issuer]                NVARCHAR (256)     NOT NULL,
    [AudiencesJson]         NVARCHAR (MAX)     NOT NULL,
    [AuthenticationMethods] NVARCHAR (128)     NOT NULL,
    [ClaimsJson]            NVARCHAR (MAX)     NOT NULL,
    [IssuedAtUtc]           DATETIMEOFFSET (7) NOT NULL,
    [ExpiresAtUtc]          DATETIMEOFFSET (7) NOT NULL,
    [RevokedAtUtc]          DATETIMEOFFSET (7) NULL,
    [RevocationReason]      NVARCHAR (128)     NULL,
    CONSTRAINT [PK_IdentityJwtOpaqueAccessTokens] PRIMARY KEY NONCLUSTERED ([Id] ASC)
);

GO
CREATE UNIQUE CLUSTERED INDEX [IX_IdentityJwtOpaqueAccessTokens_TokenHash]
    ON [dbo].[IdentityJwtOpaqueAccessTokens]([TokenHash] ASC);

GO
CREATE NONCLUSTERED INDEX [IX_IdentityJwtOpaqueAccessTokens_JwtId]
    ON [dbo].[IdentityJwtOpaqueAccessTokens]([JwtId] ASC);

GO
CREATE NONCLUSTERED INDEX [IX_IdentityJwtOpaqueAccessTokens_SessionId]
    ON [dbo].[IdentityJwtOpaqueAccessTokens]([SessionId] ASC);

GO
CREATE NONCLUSTERED INDEX [IX_IdentityJwtOpaqueAccessTokens_UserId]
    ON [dbo].[IdentityJwtOpaqueAccessTokens]([UserId] ASC);

GO
CREATE NONCLUSTERED INDEX [IX_IdentityJwtOpaqueAccessTokens_ExpiresAtUtc]
    ON [dbo].[IdentityJwtOpaqueAccessTokens]([ExpiresAtUtc] ASC);
