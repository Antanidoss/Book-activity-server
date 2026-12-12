using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class AddAchievementProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "achievement_profiles",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    EarnedIds = table.Column<string[]>(type: "text[]", nullable: false),
                    ContributionIds = table.Column<string>(type: "jsonb", nullable: false),
                    FeaturedIds = table.Column<string[]>(type: "text[]", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_achievement_profiles", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_achievement_profiles_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Freeze the initial catalog and import observed progress before the upgraded API accepts writes.
            migrationBuilder.Sql("""
                CREATE VIEW achievement_activity ("UserId", "Activity", "Metric", "TargetId") AS
                SELECT a."UserId", 'finished', 'finished', a."BookId" FROM active_books a WHERE a."ReadingFraction" >= 1
                UNION ALL
                SELECT a."UserId", 'finished', 'authors', b."AuthorId" FROM active_books a
                JOIN book_author b ON b."BookId" = a."BookId" WHERE a."ReadingFraction" >= 1
                UNION ALL
                SELECT a."UserId", 'finished', 'categories', b."CategoryId" FROM active_books a
                JOIN book_category b ON b."BookId" = a."BookId" WHERE a."ReadingFraction" >= 1
                UNION ALL
                SELECT a."UserId", 'finished', 'genre:' || c."Title", a."BookId" FROM active_books a
                JOIN book_category b ON b."BookId" = a."BookId"
                JOIN categories c ON c."Id" = b."CategoryId" WHERE a."ReadingFraction" >= 1
                UNION ALL
                SELECT "UserId", 'wanted', 'wanted', "BookId" FROM wanted_books
                UNION ALL
                SELECT "UserIdWhoSubscribed", 'following', 'following', "SubscribedUserId" FROM subscriptions
                UNION ALL
                SELECT "UserId", 'reviews', 'reviews', "BookId" FROM book_opinions
                UNION ALL
                SELECT "UserId", 'posts', 'posts', "Id" FROM posts
                UNION ALL
                SELECT p."UserId", 'posts', 'mentioned-books', b."BookId" FROM posts p
                JOIN post_books b ON b."PostId" = p."Id"
                UNION ALL
                SELECT a."UserId", 'quotes', 'quotes', n."Id" FROM book_notes n
                JOIN active_books a ON a."Id" = n."ActiveBookId" WHERE n."IsQuote"
                UNION ALL
                SELECT "UserId", 'comments', 'comments', "Id" FROM post_comments
                UNION ALL
                SELECT "UserId", 'comments', 'replies', "Id" FROM post_comments WHERE "ParentId" IS NOT NULL
                UNION ALL
                SELECT "UserId", 'comments', 'discussions', "PostId" FROM post_comments
                UNION ALL
                SELECT "UserId", 'liked-posts', 'liked-posts', "PostId" FROM post_likes
                UNION ALL
                SELECT l."UserIdWhoLike", 'liked-reviews', 'liked-reviews', o."Id" FROM book_opinion_likes l
                JOIN book_opinions o ON o."BookId" = l."BookId" AND o."UserId" = l."UserIdOpinion"
                UNION ALL
                SELECT l."UserIdWhoLike", 'liked-quotes', 'liked-quotes', l."BookNoteId" FROM book_note_likes l
                JOIN book_notes n ON n."Id" = l."BookNoteId" WHERE n."IsQuote"
                UNION ALL
                SELECT "UserId", 'liked-comments', 'liked-comments', "CommentId" FROM post_comment_likes;

                WITH genres(metric, aliases) AS (VALUES
                    ('detective', ARRAY['детективы', 'детектив', 'detective', 'detective fiction', 'mystery', 'mysteries', 'mystery fiction', 'detective and mystery fiction']),
                    ('fantasy', ARRAY['фэнтези', 'фентези', 'fantasy', 'fantasy fiction']),
                    ('science-fiction', ARRAY['научная фантастика', 'science fiction', 'sci-fi']),
                    ('adventure', ARRAY['приключения', 'adventure', 'adventure fiction']),
                    ('dystopia', ARRAY['антиутопии', 'антиутопия', 'dystopias', 'dystopia', 'dystopian fiction']),
                    ('horror', ARRAY['ужасы', 'horror', 'horror fiction']),
                    ('thriller', ARRAY['триллеры', 'триллер', 'thrillers', 'thriller', 'suspense fiction']),
                    ('romance', ARRAY['любовные романы', 'любовный роман', 'romance', 'romance fiction']),
                    ('historical', ARRAY['исторические романы', 'исторический роман', 'historical fiction', 'historical novels']),
                    ('classics', ARRAY['классика', 'classics', 'classic literature']),
                    ('fairy-tales', ARRAY['сказки', 'сказка', 'fairy tales', 'folktales']),
                    ('poetry', ARRAY['поэзия', 'poetry', 'poems']),
                    ('plays', ARRAY['пьесы', 'пьеса', 'plays', 'stage plays']),
                    ('memoirs', ARRAY['биографии и мемуары', 'biography and memoir', 'biographies and memoirs', 'biography', 'memoirs']),
                    ('philosophy', ARRAY['философия', 'philosophy']),
                    ('psychology', ARRAY['психология', 'psychology']),
                    ('business', ARRAY['бизнес', 'business']),
                    ('technology', ARRAY['информационные технологии', 'it', 'information technology', 'computer science'])
                ), milestones(metric, thresholds, ordering, cumulative) AS (VALUES
                    ('finished', ARRAY[1, 3, 5, 10, 20, 50, 100, 200], 1, true),
                    ('authors', ARRAY[3, 5, 10, 20], 2, true),
                    ('categories', ARRAY[3, 5, 10, 15], 3, true),
                    ('wanted', ARRAY[1, 5, 10, 20, 50], 4, false),
                    ('following', ARRAY[1, 5, 10], 5, false),
                    ('reviews', ARRAY[1, 3, 5, 10, 20, 50, 100, 200], 6, true),
                    ('posts', ARRAY[1, 3, 5, 10, 20, 50, 100, 200], 7, true),
                    ('quotes', ARRAY[1, 3, 5, 10, 20, 50, 100, 200], 8, true),
                    ('mentioned-books', ARRAY[1, 5], 9, true),
                    ('comments', ARRAY[1, 3, 5, 10, 20, 50, 100, 200], 10, true),
                    ('replies', ARRAY[1, 5, 10, 25], 11, true),
                    ('discussions', ARRAY[3, 10, 25, 50], 12, true),
                    ('liked-posts', ARRAY[1, 5, 10, 25, 50, 100], 13, false),
                    ('liked-reviews', ARRAY[1, 5, 10, 25], 14, false),
                    ('liked-quotes', ARRAY[1, 5, 10], 15, false),
                    ('liked-comments', ARRAY[1, 5, 10], 16, false),
                    ('detective', ARRAY[5], 17, true),
                    ('fantasy', ARRAY[5], 18, true),
                    ('science-fiction', ARRAY[5], 19, true),
                    ('adventure', ARRAY[5], 20, true),
                    ('dystopia', ARRAY[5], 21, true),
                    ('horror', ARRAY[5], 22, true),
                    ('thriller', ARRAY[5], 23, true),
                    ('romance', ARRAY[5], 24, true),
                    ('historical', ARRAY[5], 25, true),
                    ('classics', ARRAY[5], 26, true),
                    ('fairy-tales', ARRAY[5], 27, true),
                    ('poetry', ARRAY[5], 28, true),
                    ('plays', ARRAY[5], 29, true),
                    ('memoirs', ARRAY[5], 30, true),
                    ('philosophy', ARRAY[5], 31, true),
                    ('psychology', ARRAY[5], 32, true),
                    ('business', ARRAY[5], 33, true),
                    ('technology', ARRAY[5], 34, true)
                ), distinct_activity AS (
                    SELECT DISTINCT a."UserId", coalesce(g.metric, a."Metric") AS "Metric", a."TargetId"
                    FROM achievement_activity a LEFT JOIN genres g
                        ON starts_with(a."Metric", 'genre:') AND lower(trim(substr(a."Metric", length('genre:') + 1)) COLLATE pg_c_utf8) = ANY(g.aliases)
                ), ranked AS (
                    SELECT *, row_number() OVER (PARTITION BY "UserId", "Metric" ORDER BY "TargetId") AS ordinal
                    FROM distinct_activity
                ), totals AS (
                    SELECT "UserId", metric, thresholds, ordering, cumulative,
                           array_agg("TargetId" ORDER BY "TargetId") AS ids
                    FROM ranked JOIN milestones ON metric = "Metric"
                    WHERE ordinal <= thresholds[cardinality(thresholds)]
                    GROUP BY "UserId", metric, thresholds, ordering, cumulative
                ), earned AS (
                    SELECT "UserId", array_agg(metric || '-' || threshold ORDER BY ordering, threshold) AS badges
                    FROM totals CROSS JOIN LATERAL unnest(thresholds) threshold
                    WHERE cardinality(ids) >= threshold GROUP BY "UserId"
                ), progress AS (
                    SELECT "UserId", jsonb_object_agg(metric, ids) AS history FROM totals
                    WHERE cumulative AND cardinality(ids) < thresholds[cardinality(thresholds)] GROUP BY "UserId"
                )
                INSERT INTO achievement_profiles ("UserId", "EarnedIds", "ContributionIds")
                SELECT u."Id", coalesce(e.badges, ARRAY[]::text[]), coalesce(p.history, '{}'::jsonb)
                FROM users u LEFT JOIN earned e ON e."UserId" = u."Id" LEFT JOIN progress p ON p."UserId" = u."Id";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW achievement_activity");
            migrationBuilder.DropTable(
                name: "achievement_profiles");
        }
    }
}
