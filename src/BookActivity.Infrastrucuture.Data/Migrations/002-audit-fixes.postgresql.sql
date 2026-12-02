DO $migration$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM "SchemaMigrations" WHERE "Version" = 2) THEN
        ALTER TABLE "OutboxMessages" ADD COLUMN IF NOT EXISTS "StreamKey" character varying(200);
        ALTER TABLE "OutboxMessages" ADD COLUMN IF NOT EXISTS "Attempts" integer NOT NULL DEFAULT 0;
        ALTER TABLE "OutboxMessages" ADD COLUMN IF NOT EXISTS "NextAttemptAt" timestamp with time zone;
        ALTER TABLE "OutboxMessages" ADD COLUMN IF NOT EXISTS "LastError" character varying(1000);
        UPDATE "OutboxMessages" SET "StreamKey" = CASE
            WHEN "MessageType" = 'NotificationModel' THEN 'notification:' || ("Payload"::jsonb ->> 'NotificationId')
            ELSE 'active-book:' || ("Payload"::jsonb ->> 'AggregateId') END
        WHERE "StreamKey" IS NULL;
        ALTER TABLE "OutboxMessages" ALTER COLUMN "StreamKey" SET NOT NULL;
        CREATE INDEX IF NOT EXISTS "IX_OutboxMessages_StreamKey_Id" ON "OutboxMessages" ("StreamKey", "Id");
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_BookOpinions_Grade' AND conrelid = '"BookOpinions"'::regclass) THEN
            ALTER TABLE "BookOpinions" ADD CONSTRAINT "CK_BookOpinions_Grade" CHECK ("Grade" >= 0 AND "Grade" <= 5);
        END IF;
        INSERT INTO "SchemaMigrations" ("Version") VALUES (2);
    END IF;
END $migration$;
