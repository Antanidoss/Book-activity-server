IF COL_LENGTH('BookNotes', 'QuoteFileVersion') IS NULL ALTER TABLE [BookNotes] ADD [QuoteFileVersion] uniqueidentifier NULL;
IF COL_LENGTH('BookNotes', 'QuoteLocation') IS NULL ALTER TABLE [BookNotes] ADD [QuoteLocation] nvarchar(2048) NULL;
