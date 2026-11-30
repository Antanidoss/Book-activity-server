-- Stop all application instances before running this transaction.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
INSERT INTO [Subscriptions] ([SubscribedUserId], [UserIdWhoSubscribed], [TimeOfCreation], [TimeOfUpdate])
SELECT s.[SubscribedUserId], s.[UserIdWhoSubscribed], s.[TimeOfCreation], s.[TimeOfUpdate]
FROM [Subscribers] s WITH (TABLOCKX, HOLDLOCK)
WHERE NOT EXISTS (
    SELECT 1 FROM [Subscriptions] t WITH (TABLOCKX, HOLDLOCK)
    WHERE t.[SubscribedUserId] = s.[SubscribedUserId]
      AND t.[UserIdWhoSubscribed] = s.[UserIdWhoSubscribed]
);
COMMIT TRANSACTION;
