-- Additive upgrade for databases created before multiple book mentions.
IF OBJECT_ID(N'[PostBooks]', N'U') IS NULL
BEGIN
    CREATE TABLE [PostBooks] (
        [PostId] uniqueidentifier NOT NULL,
        [BookId] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_PostBooks] PRIMARY KEY ([PostId], [BookId]),
        CONSTRAINT [FK_PostBooks_Posts_PostId] FOREIGN KEY ([PostId]) REFERENCES [Posts] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_PostBooks_Books_BookId] FOREIGN KEY ([BookId]) REFERENCES [Books] ([Id]) ON DELETE CASCADE
    );
    CREATE INDEX [IX_PostBooks_BookId] ON [PostBooks] ([BookId]);
END;
