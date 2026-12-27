using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class OptimizeCatalogQueries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_active_books_BookId",
                table: "active_books");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.AddColumn<string>(
                name: "TitleKey",
                table: "books",
                type: "text",
                nullable: true,
                computedColumnSql: "upper(\"Title\" COLLATE \"pg_c_utf8\")",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "NameKey",
                table: "authors",
                type: "text",
                nullable: true,
                computedColumnSql: "upper((\"FirstName\" || ' ' || \"Surname\") COLLATE \"pg_c_utf8\")",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalNameKey",
                table: "authors",
                type: "text",
                nullable: true,
                computedColumnSql: "upper(\"OriginalName\" COLLATE \"pg_c_utf8\")",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_books_TimeOfCreation_Id",
                table: "books",
                columns: new[] { "TimeOfCreation", "Id" },
                descending: new[] { true, false });

            migrationBuilder.CreateIndex(
                name: "IX_books_TitleKey",
                table: "books",
                column: "TitleKey")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_books_TitleKey_Exact",
                table: "books",
                column: "TitleKey");

            migrationBuilder.CreateIndex(
                name: "IX_authors_NameKey",
                table: "authors",
                column: "NameKey")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_authors_NameKey_Exact",
                table: "authors",
                column: "NameKey");

            migrationBuilder.CreateIndex(
                name: "IX_authors_OriginalNameKey",
                table: "authors",
                column: "OriginalNameKey")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_authors_OriginalNameKey_Exact",
                table: "authors",
                column: "OriginalNameKey");

            migrationBuilder.CreateIndex(
                name: "IX_active_books_BookId_UserId",
                table: "active_books",
                columns: new[] { "BookId", "UserId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_books_TimeOfCreation_Id",
                table: "books");

            migrationBuilder.DropIndex(
                name: "IX_books_TitleKey",
                table: "books");

            migrationBuilder.DropIndex(
                name: "IX_books_TitleKey_Exact",
                table: "books");

            migrationBuilder.DropIndex(
                name: "IX_authors_NameKey",
                table: "authors");

            migrationBuilder.DropIndex(
                name: "IX_authors_NameKey_Exact",
                table: "authors");

            migrationBuilder.DropIndex(
                name: "IX_authors_OriginalNameKey",
                table: "authors");

            migrationBuilder.DropIndex(
                name: "IX_authors_OriginalNameKey_Exact",
                table: "authors");

            migrationBuilder.DropIndex(
                name: "IX_active_books_BookId_UserId",
                table: "active_books");

            migrationBuilder.DropColumn(
                name: "TitleKey",
                table: "books");

            migrationBuilder.DropColumn(
                name: "NameKey",
                table: "authors");

            migrationBuilder.DropColumn(
                name: "OriginalNameKey",
                table: "authors");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateIndex(
                name: "IX_active_books_BookId",
                table: "active_books",
                column: "BookId");
        }
    }
}
