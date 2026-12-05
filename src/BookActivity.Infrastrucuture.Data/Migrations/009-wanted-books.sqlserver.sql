IF OBJECT_ID(N'[WantedBooks]', N'U') IS NULL
    CREATE TABLE [WantedBooks] ([UserId] uniqueidentifier NOT NULL REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE, [BookId] uniqueidentifier NOT NULL REFERENCES [Books] ([Id]) ON DELETE CASCADE, CONSTRAINT [PK_WantedBooks] PRIMARY KEY ([UserId], [BookId]));
