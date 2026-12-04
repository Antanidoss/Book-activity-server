ALTER TABLE "BookNotes" ADD COLUMN IF NOT EXISTS "QuoteFileVersion" uuid NULL;
ALTER TABLE "BookNotes" ADD COLUMN IF NOT EXISTS "QuoteLocation" character varying(2048) NULL;
