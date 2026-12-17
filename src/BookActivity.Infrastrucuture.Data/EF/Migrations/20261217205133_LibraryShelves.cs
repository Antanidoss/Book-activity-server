using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class LibraryShelves : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "ShelfOrder",
                table: "users",
                type: "text[]",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "library_plans",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    AddedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_library_plans", x => new { x.UserId, x.BookId });
                    table.ForeignKey(
                        name: "FK_library_plans_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_library_plans_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_library_plans_BookId",
                table: "library_plans",
                column: "BookId");

            // Earlier memberships have no timestamp. Preserve them without publishing private books.
            migrationBuilder.Sql("""
                INSERT INTO library_plans ("UserId", "BookId", "AddedAt")
                SELECT p."UserId", p."BookId", CURRENT_TIMESTAMP
                FROM (
                    SELECT "UserId", "BookId" FROM wanted_books
                    UNION
                    SELECT s."UserId", i."BookId"
                    FROM book_shelves s JOIN book_shelf_items i ON i."ShelfId" = s."Id"
                ) p
                WHERE NOT EXISTS (
                    SELECT 1 FROM active_books a WHERE a."UserId" = p."UserId" AND a."BookId" = p."BookId"
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "library_plans");

            migrationBuilder.DropColumn(
                name: "ShelfOrder",
                table: "users");
        }
    }
}
