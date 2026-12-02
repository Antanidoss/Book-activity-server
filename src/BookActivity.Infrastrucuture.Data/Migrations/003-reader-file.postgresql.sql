DO $migration$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM "SchemaMigrations" WHERE "Version" = 3) THEN
        CREATE TABLE IF NOT EXISTS "ReaderFiles" (
            "ActiveBookId" uuid PRIMARY KEY REFERENCES "ActiveBooks" ("Id") ON DELETE CASCADE,
            "Version" uuid NOT NULL,
            "PositionVersion" uuid NOT NULL,
            "Position" character varying(2048),
            "FileName" character varying(255) NOT NULL,
            "Content" bytea NOT NULL
        );
        CREATE TABLE IF NOT EXISTS "ReaderNotes" (
            "Id" uuid PRIMARY KEY,
            "ActiveBookId" uuid NOT NULL REFERENCES "ActiveBooks" ("Id") ON DELETE CASCADE,
            "Text" character varying(30000) NOT NULL,
            "FileVersion" uuid,
            "Position" character varying(2048),
            "UpdatedAt" timestamp with time zone NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_ReaderNotes_ActiveBookId" ON "ReaderNotes" ("ActiveBookId");
        INSERT INTO "SchemaMigrations" ("Version") VALUES (3);
    END IF;
END $migration$;
