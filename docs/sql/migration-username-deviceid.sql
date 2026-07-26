-- Migration: Add Username and DeviceId columns to identity.AspNetUsers
-- Run this after deploying the code that removed [NotMapped] from these properties.
-- 
-- Usage:
--   psql -h localhost -U payguard -d payguard -f docs/sql/migration-username-deviceid.sql

ALTER TABLE identity."AspNetUsers" 
ADD COLUMN IF NOT EXISTS "Username" text NULL,
ADD COLUMN IF NOT EXISTS "DeviceId" text NULL;

-- Create an index on Username for faster uniqueness checks
CREATE INDEX IF NOT EXISTS idx_aspnetusers_username ON identity."AspNetUsers" ("Username");

-- Note: The uniqueness constraint uses the normalized/canonical form.
-- If you need to enforce uniqueness at the DB level in the future,
-- add a computed column for the canonical key:
-- ALTER TABLE identity."AspNetUsers" ADD COLUMN "UsernameCanonical" text GENERATED ALWAYS AS (LOWER(REGEXP_REPLACE("Username", '[-_]', '', 'g'))) STORED;
-- CREATE UNIQUE INDEX IF NOT EXISTS idx_aspnetusers_username_canonical ON identity."AspNetUsers" ("UsernameCanonical") WHERE "UsernameCanonical" IS NOT NULL;
