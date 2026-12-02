IF NOT EXISTS (SELECT 1 FROM [SchemaMigrations] WHERE [Version] = 2)
BEGIN
    IF COL_LENGTH('OutboxMessages', 'StreamKey') IS NULL
        ALTER TABLE [OutboxMessages] ADD [StreamKey] nvarchar(200) NULL;
    IF COL_LENGTH('OutboxMessages', 'Attempts') IS NULL
        ALTER TABLE [OutboxMessages] ADD [Attempts] int NOT NULL DEFAULT 0;
    IF COL_LENGTH('OutboxMessages', 'NextAttemptAt') IS NULL
        ALTER TABLE [OutboxMessages] ADD [NextAttemptAt] datetime2 NULL;
    IF COL_LENGTH('OutboxMessages', 'LastError') IS NULL
        ALTER TABLE [OutboxMessages] ADD [LastError] nvarchar(1000) NULL;
    EXEC(N'UPDATE [OutboxMessages] SET [StreamKey] = CASE
        WHEN [MessageType] = ''NotificationModel'' THEN ''notification:'' + JSON_VALUE([Payload], ''$.NotificationId'')
        ELSE ''active-book:'' + JSON_VALUE([Payload], ''$.AggregateId'') END WHERE [StreamKey] IS NULL');
    ALTER TABLE [OutboxMessages] ALTER COLUMN [StreamKey] nvarchar(200) NOT NULL;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_OutboxMessages_StreamKey_Id' AND object_id = OBJECT_ID('OutboxMessages'))
        EXEC(N'CREATE INDEX [IX_OutboxMessages_StreamKey_Id] ON [OutboxMessages] ([StreamKey], [Id])');
    IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_BookOpinions_Grade' AND parent_object_id = OBJECT_ID('BookOpinions'))
        ALTER TABLE [BookOpinions] WITH CHECK ADD CONSTRAINT [CK_BookOpinions_Grade] CHECK ([Grade] >= 0 AND [Grade] <= 5);
    INSERT INTO [SchemaMigrations] ([Version]) VALUES (2);
END;
