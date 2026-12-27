-- Opt-in local development only. Apply once to an explicitly selected,
-- isolated Users database after its existing schema has been initialized.
-- Do not apply to a new database initialized from the current EF model:
-- EnsureCreated already includes this table. This script never drops data.
CREATE TABLE users_schema."LocalSessionGenerations" (
    "SessionDigest" character varying(64) NOT NULL,
    "UserId" bigint NOT NULL,
    "Origin" timestamp with time zone NOT NULL,
    "LastActivity" timestamp with time zone NOT NULL,
    "Revoked" boolean NOT NULL,
    CONSTRAINT "PK_LocalSessionGenerations" PRIMARY KEY ("SessionDigest")
);
