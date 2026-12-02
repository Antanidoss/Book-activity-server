DO $migration$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM "SchemaMigrations" WHERE "Version" = 4) THEN
        ALTER TABLE "ReaderNotes" ADD COLUMN IF NOT EXISTS "Version" uuid;
        UPDATE "ReaderNotes" SET "Version" = gen_random_uuid() WHERE "Version" IS NULL;
        ALTER TABLE "ReaderNotes" ALTER COLUMN "Version" SET NOT NULL;
        INSERT INTO "SchemaMigrations" ("Version") VALUES (4);
    END IF;
END $migration$;
