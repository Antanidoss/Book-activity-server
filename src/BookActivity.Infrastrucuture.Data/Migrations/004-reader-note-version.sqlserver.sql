IF NOT EXISTS (SELECT 1 FROM [SchemaMigrations] WHERE [Version] = 4)
BEGIN
    IF COL_LENGTH('ReaderNotes', 'Version') IS NULL
        ALTER TABLE [ReaderNotes] ADD [Version] uniqueidentifier NULL;
    EXEC(N'UPDATE [ReaderNotes] SET [Version] = NEWID() WHERE [Version] IS NULL');
    EXEC(N'ALTER TABLE [ReaderNotes] ALTER COLUMN [Version] uniqueidentifier NOT NULL');
    INSERT INTO [SchemaMigrations] ([Version]) VALUES (4);
END;
