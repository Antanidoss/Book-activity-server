ALTER TABLE "ActiveBooks" ALTER COLUMN "TotalNumberPages" DROP NOT NULL;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'ActiveBooks' AND column_name = 'ReadingFraction') THEN
        ALTER TABLE "ActiveBooks" ADD COLUMN "ReadingFraction" double precision NOT NULL DEFAULT 0;
        UPDATE "ActiveBooks" SET "ReadingFraction" = CASE WHEN "TotalNumberPages" > 0 THEN LEAST(1.0, GREATEST(0.0, "NumberPagesRead"::double precision / "TotalNumberPages")) ELSE 0 END;
    END IF;
END $$;
ALTER TABLE "ActiveBooks" ADD COLUMN IF NOT EXISTS "ProgressRestorePending" boolean NOT NULL DEFAULT FALSE;
