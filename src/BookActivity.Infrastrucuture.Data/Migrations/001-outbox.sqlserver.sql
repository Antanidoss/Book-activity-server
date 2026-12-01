IF OBJECT_ID(N'SchemaMigrations', N'U') IS NULL
    CREATE TABLE [SchemaMigrations] ([Version] int NOT NULL PRIMARY KEY);
IF NOT EXISTS (SELECT 1 FROM [SchemaMigrations] WHERE [Version] = 1)
BEGIN
    IF OBJECT_ID(N'OutboxMessages', N'U') IS NULL
        CREATE TABLE [OutboxMessages] (
            [Id] bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
            [MessageType] nvarchar(100) NOT NULL,
            [Payload] nvarchar(max) NOT NULL
        );
    INSERT INTO [SchemaMigrations] ([Version]) VALUES (1);
END;
