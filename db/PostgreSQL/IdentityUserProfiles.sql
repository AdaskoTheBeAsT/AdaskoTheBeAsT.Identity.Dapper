-- Identity user profiles table (default PostgreSQL options, UUID user keys).
-- Change UUID to VARCHAR(450), INTEGER, or BIGINT to match aspnetusers.Id for other key types.

CREATE TABLE IF NOT EXISTS "public"."identity_user_profiles" (
    UserId        UUID NOT NULL PRIMARY KEY REFERENCES "public"."aspnetusers" (Id) ON DELETE CASCADE,
    ProfileJson   JSONB NOT NULL,
    SchemaVersion INTEGER NOT NULL CHECK (SchemaVersion > 0),
    Revision      VARCHAR(36) NOT NULL,
    UpdatedAt     BIGINT NOT NULL
);
