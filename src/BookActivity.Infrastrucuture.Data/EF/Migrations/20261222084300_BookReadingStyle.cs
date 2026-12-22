using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class BookReadingStyle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int[]>(
                name: "StyleRatings",
                table: "book_impressions",
                type: "integer[]",
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "Formats",
                table: "book_analyses",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "StyleGroups",
                table: "book_analyses",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<int[]>(
                name: "StyleScores",
                table: "book_analyses",
                type: "integer[]",
                nullable: true);

            // Invalidation must also survive a rollback to a worker that only writes traits and tags.
            migrationBuilder.Sql("""
                CREATE FUNCTION clear_invalidated_reading_style() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    NEW."StyleScores" := NULL;
                    NEW."StyleGroups" := NULL;
                    NEW."Formats" := NULL;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER clear_reading_style BEFORE UPDATE OF "SourceUpdatedAt" ON book_analyses
                FOR EACH ROW WHEN (NEW."SourceUpdatedAt" IS NULL)
                EXECUTE FUNCTION clear_invalidated_reading_style();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER clear_reading_style ON book_analyses;
                DROP FUNCTION clear_invalidated_reading_style();
                """);

            migrationBuilder.DropColumn(
                name: "StyleRatings",
                table: "book_impressions");

            migrationBuilder.DropColumn(
                name: "Formats",
                table: "book_analyses");

            migrationBuilder.DropColumn(
                name: "StyleGroups",
                table: "book_analyses");

            migrationBuilder.DropColumn(
                name: "StyleScores",
                table: "book_analyses");
        }
    }
}
