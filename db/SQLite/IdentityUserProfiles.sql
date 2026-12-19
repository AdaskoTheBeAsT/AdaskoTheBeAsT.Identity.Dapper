CREATE TABLE IF NOT EXISTS identity_user_profiles (
    UserId        NOT NULL PRIMARY KEY REFERENCES aspnetusers(Id) ON DELETE CASCADE,
    ProfileJson   TEXT NOT NULL CHECK (json_valid(ProfileJson)),
    SchemaVersion INTEGER NOT NULL CHECK (SchemaVersion > 0),
    Revision      TEXT NOT NULL,
    UpdatedAt     INTEGER NOT NULL
);
