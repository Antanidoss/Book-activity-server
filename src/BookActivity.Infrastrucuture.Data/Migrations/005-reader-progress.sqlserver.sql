IF COL_LENGTH('ActiveBooks', 'ReadingFraction') IS NULL
BEGIN
    ALTER TABLE [ActiveBooks] ADD [ReadingFraction] float NOT NULL CONSTRAINT [DF_ActiveBooks_ReadingFraction] DEFAULT 0;
    EXEC(N'UPDATE [ActiveBooks] SET [ReadingFraction] = CASE WHEN [TotalNumberPages] > 0 THEN CASE WHEN [NumberPagesRead] >= [TotalNumberPages] THEN 1.0 WHEN [NumberPagesRead] < 0 THEN 0.0 ELSE CAST([NumberPagesRead] AS float) / [TotalNumberPages] END ELSE 0 END');
END;
ALTER TABLE [ActiveBooks] ALTER COLUMN [TotalNumberPages] int NULL;
