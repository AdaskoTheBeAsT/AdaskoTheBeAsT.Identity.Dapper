-- Identity user profiles table (Oracle 21c+ native JSON column, default options, RAW(16) GUID user keys).
-- Change RAW(16) to CHAR(36), INTEGER, or NUMBER(19) to match ASPNETUSERS.Id for other key types.

BEGIN EXECUTE IMMEDIATE 'CREATE TABLE "IDENTITY_USER_PROFILES" ( UserId        RAW(16) NOT NULL PRIMARY KEY REFERENCES "ASPNETUSERS" (Id) ON DELETE CASCADE, ProfileJson   JSON NOT NULL, SchemaVersion INTEGER NOT NULL CHECK (SchemaVersion > 0), Revision      VARCHAR2(36) NOT NULL, UpdatedAt     NUMBER(19) NOT NULL )'; EXCEPTION WHEN OTHERS THEN IF SQLCODE <> -955 THEN RAISE; END IF; END;
/
