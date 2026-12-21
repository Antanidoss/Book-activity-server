using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class ReaderDna : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "book_analyses",
                columns: table => new
                {
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceUpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RetryAfter = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Scores = table.Column<int[]>(type: "integer[]", nullable: false),
                    Reasons = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_analyses", x => x.BookId);
                    table.ForeignKey(
                        name: "FK_book_analyses_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "book_impressions",
                columns: table => new
                {
                    ActiveBookId = table.Column<Guid>(type: "uuid", nullable: false),
                    Liked = table.Column<string[]>(type: "text[]", nullable: false),
                    Pace = table.Column<string>(type: "text", nullable: true),
                    Mood = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_impressions", x => x.ActiveBookId);
                    table.ForeignKey(
                        name: "FK_book_impressions_active_books_ActiveBookId",
                        column: x => x.ActiveBookId,
                        principalTable: "active_books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "dna_usage",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Requests = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dna_usage", x => x.Day);
                });
            // Invalidate cached and in-flight analyses on input changes, including bulk catalog imports.
            migrationBuilder.Sql("""
                CREATE FUNCTION invalidate_book_analysis() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_TABLE_NAME = 'books' THEN
                        UPDATE book_analyses SET "SourceUpdatedAt" = NULL, "RetryAfter" = NULL
                        WHERE "BookId" = NEW."Id";
                    ELSIF TG_TABLE_NAME = 'authors' THEN
                        UPDATE book_analyses SET "SourceUpdatedAt" = NULL, "RetryAfter" = NULL
                        WHERE "BookId" IN (SELECT "BookId" FROM book_author WHERE "AuthorId" = NEW."Id");
                    ELSIF TG_TABLE_NAME = 'categories' THEN
                        UPDATE book_analyses SET "SourceUpdatedAt" = NULL, "RetryAfter" = NULL
                        WHERE "BookId" IN (SELECT "BookId" FROM book_category WHERE "CategoryId" = NEW."Id");
                    ELSE
                        UPDATE book_analyses SET "SourceUpdatedAt" = NULL, "RetryAfter" = NULL
                        WHERE "BookId" IN (OLD."BookId", NEW."BookId");
                    END IF;
                    RETURN NULL;
                END;
                $$;

                CREATE TRIGGER dna_book AFTER UPDATE OF "Title", "Description" ON books
                FOR EACH ROW WHEN ((OLD."Title", OLD."Description") IS DISTINCT FROM (NEW."Title", NEW."Description"))
                EXECUTE FUNCTION invalidate_book_analysis();

                CREATE TRIGGER dna_author AFTER UPDATE OF "FirstName", "Surname" ON authors
                FOR EACH ROW WHEN ((OLD."FirstName", OLD."Surname") IS DISTINCT FROM (NEW."FirstName", NEW."Surname"))
                EXECUTE FUNCTION invalidate_book_analysis();

                CREATE TRIGGER dna_category AFTER UPDATE OF "Title" ON categories
                FOR EACH ROW WHEN (OLD."Title" IS DISTINCT FROM NEW."Title")
                EXECUTE FUNCTION invalidate_book_analysis();

                CREATE TRIGGER dna_book_author AFTER INSERT OR DELETE OR UPDATE OF "AuthorId", "BookId" ON book_author
                FOR EACH ROW EXECUTE FUNCTION invalidate_book_analysis();
                CREATE TRIGGER dna_book_category AFTER INSERT OR DELETE OR UPDATE OF "CategoryId", "BookId" ON book_category
                FOR EACH ROW EXECUTE FUNCTION invalidate_book_analysis();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER dna_book ON books;
                DROP TRIGGER dna_author ON authors;
                DROP TRIGGER dna_category ON categories;
                DROP TRIGGER dna_book_author ON book_author;
                DROP TRIGGER dna_book_category ON book_category;
                DROP FUNCTION invalidate_book_analysis();
                """);

            migrationBuilder.DropTable(
                name: "book_analyses");

            migrationBuilder.DropTable(
                name: "book_impressions");

            migrationBuilder.DropTable(
                name: "dna_usage");
        }
    }
}
