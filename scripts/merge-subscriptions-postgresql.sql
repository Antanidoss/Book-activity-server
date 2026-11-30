-- Stop all application instances before running this transaction.
BEGIN;
LOCK TABLE "Subscribers", "Subscriptions" IN ACCESS EXCLUSIVE MODE;
INSERT INTO "Subscriptions" ("SubscribedUserId", "UserIdWhoSubscribed", "TimeOfCreation", "TimeOfUpdate")
SELECT s."SubscribedUserId", s."UserIdWhoSubscribed", s."TimeOfCreation", s."TimeOfUpdate"
FROM "Subscribers" s
WHERE NOT EXISTS (
    SELECT 1 FROM "Subscriptions" t
    WHERE t."SubscribedUserId" = s."SubscribedUserId"
      AND t."UserIdWhoSubscribed" = s."UserIdWhoSubscribed"
);
COMMIT;
