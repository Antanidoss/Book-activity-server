IF NOT EXISTS (SELECT 1 FROM [SchemaMigrations] WHERE [Version] = 3)
BEGIN
    IF OBJECT_ID(N'ReaderFiles', N'U') IS NULL
        CREATE TABLE [ReaderFiles] (
            [ActiveBookId] uniqueidentifier NOT NULL PRIMARY KEY REFERENCES [ActiveBooks] ([Id]) ON DELETE CASCADE,
            [Version] uniqueidentifier NOT NULL,
            [PositionVersion] uniqueidentifier NOT NULL,
            [Position] nvarchar(2048) NULL,
            [FileName] nvarchar(255) NOT NULL,
            [Content] varbinary(max) NOT NULL
        );
    IF OBJECT_ID(N'ReaderNotes', N'U') IS NULL
    BEGIN
        CREATE TABLE [ReaderNotes] (
            [Id] uniqueidentifier NOT NULL PRIMARY KEY,
            [ActiveBookId] uniqueidentifier NOT NULL REFERENCES [ActiveBooks] ([Id]) ON DELETE CASCADE,
            [Text] nvarchar(max) NOT NULL,
            [FileVersion] uniqueidentifier NULL,
            [Position] nvarchar(2048) NULL,
            [UpdatedAt] datetime2 NOT NULL
        );
        CREATE INDEX [IX_ReaderNotes_ActiveBookId] ON [ReaderNotes] ([ActiveBookId]);
    END;
    INSERT INTO [SchemaMigrations] ([Version]) VALUES (3);
END;
