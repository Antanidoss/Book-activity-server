using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class BookDnaVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AnalysisVersion",
                table: "book_analyses",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION clear_invalidated_reading_style() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    NEW."StyleScores" := NULL;
                    NEW."StyleGroups" := NULL;
                    NEW."Formats" := NULL;
                    NEW."AnalysisVersion" := 0;
                    RETURN NEW;
                END;
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION clear_invalidated_reading_style() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    NEW."StyleScores" := NULL;
                    NEW."StyleGroups" := NULL;
                    NEW."Formats" := NULL;
                    RETURN NEW;
                END;
                $$;
                """);

            migrationBuilder.DropColumn(
                name: "AnalysisVersion",
                table: "book_analyses");
        }
    }
}
