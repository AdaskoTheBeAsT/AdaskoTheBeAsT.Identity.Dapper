-- Identity user profiles table (default MySQL options, CHAR(36) GUID/string user keys).
-- Change CHAR(36) to INT, BIGINT, or your custom VARCHAR column type to match aspnetusers.Id.

CREATE TABLE IF NOT EXISTS `identity_user_profiles` (
    UserId        CHAR(36) NOT NULL PRIMARY KEY,
    ProfileJson   JSON NOT NULL,
    SchemaVersion INTEGER NOT NULL CHECK (SchemaVersion > 0),
    Revision      CHAR(36) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    UpdatedAt     BIGINT NOT NULL,
    CONSTRAINT `fk_identity_user_profiles_user` FOREIGN KEY (UserId) REFERENCES `aspnetusers` (Id) ON DELETE CASCADE
) ENGINE=InnoDB;
