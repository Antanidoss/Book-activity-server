using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class BookTopicTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "TagKeys",
                table: "book_analyses",
                type: "text[]",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "book_tags",
                columns: table => new
                {
                    Key = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    Name = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_tags", x => x.Key);
                });

            migrationBuilder.CreateIndex(
                name: "IX_book_analyses_TagKeys",
                table: "book_analyses",
                column: "TagKeys")
                .Annotation("Npgsql:IndexMethod", "gin");

            // A previous API version can repopulate the traits during a rollback without writing tags.
            migrationBuilder.Sql("""
                CREATE FUNCTION clear_invalidated_book_tags() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    NEW."TagKeys" := NULL;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER clear_book_tags BEFORE UPDATE OF "SourceUpdatedAt" ON book_analyses
                FOR EACH ROW WHEN (NEW."SourceUpdatedAt" IS NULL AND NEW."TagKeys" IS NOT NULL)
                EXECUTE FUNCTION clear_invalidated_book_tags();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER clear_book_tags ON book_analyses;
                DROP FUNCTION clear_invalidated_book_tags();
                """);

            migrationBuilder.DropTable(
                name: "book_tags");

            migrationBuilder.DropIndex(
                name: "IX_book_analyses_TagKeys",
                table: "book_analyses");

            migrationBuilder.DropColumn(
                name: "TagKeys",
                table: "book_analyses");
        }
    }
}
