using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class BookTagKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "GenreKeys",
                table: "book_analyses",
                type: "text[]",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_book_analyses_Formats",
                table: "book_analyses",
                column: "Formats")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION clear_invalidated_book_tags() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    NEW."TagKeys" := NULL;
                    NEW."GenreKeys" := NULL;
                    RETURN NEW;
                END;
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION clear_invalidated_book_tags() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    NEW."TagKeys" := NULL;
                    RETURN NEW;
                END;
                $$;
                """);

            migrationBuilder.DropIndex(
                name: "IX_book_analyses_Formats",
                table: "book_analyses");

            migrationBuilder.DropColumn(
                name: "GenreKeys",
                table: "book_analyses");
        }
    }
}
