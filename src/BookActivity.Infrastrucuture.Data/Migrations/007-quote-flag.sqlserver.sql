IF COL_LENGTH('BookNotes', 'IsQuote') IS NULL
    ALTER TABLE [BookNotes] ADD [IsQuote] bit NOT NULL CONSTRAINT [DF_BookNotes_IsQuote] DEFAULT 0;
