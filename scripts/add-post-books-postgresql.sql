-- Additive upgrade for databases created before multiple book mentions.
CREATE TABLE IF NOT EXISTS "PostBooks" (
    "PostId" uuid NOT NULL REFERENCES "Posts" ("Id") ON DELETE CASCADE,
    "BookId" uuid NOT NULL REFERENCES "Books" ("Id") ON DELETE CASCADE,
    CONSTRAINT "PK_PostBooks" PRIMARY KEY ("PostId", "BookId")
);
CREATE INDEX IF NOT EXISTS "IX_PostBooks_BookId" ON "PostBooks" ("BookId");
