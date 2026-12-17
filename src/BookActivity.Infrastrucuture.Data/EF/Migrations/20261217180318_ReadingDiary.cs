using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class ReadingDiary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Pages",
                table: "reading_events",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReadingNumber",
                table: "reading_events",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "ReadingNumber",
                table: "active_books",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "book_readings",
                columns: table => new
                {
                    ActiveBookId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Deadline = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_readings", x => new { x.ActiveBookId, x.Number });
                    table.ForeignKey(
                        name: "FK_book_readings_active_books_ActiveBookId",
                        column: x => x.ActiveBookId,
                        principalTable: "active_books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""
                INSERT INTO book_readings ("ActiveBookId", "Number", "StartedAt", "FinishedAt")
                SELECT b."Id", 1, b."TimeOfCreation",
                       CASE WHEN b."ReadingFraction" >= 1
                            THEN COALESCE(last_read."FinishedAt", GREATEST(b."TimeOfUpdate", b."TimeOfCreation"))
                       END
                FROM active_books b
                LEFT JOIN (
                    SELECT "ActiveBookId", MAX("Timestamp") AS "FinishedAt"
                    FROM reading_events WHERE "ProgressDelta" > 0 GROUP BY "ActiveBookId"
                ) last_read ON last_read."ActiveBookId" = b."Id";
                """);

            migrationBuilder.CreateTable(
                name: "book_shelves",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_shelves", x => x.Id);
                    table.ForeignKey(
                        name: "FK_book_shelves_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reading_goals",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Pages = table.Column<int>(type: "integer", nullable: true),
                    Days = table.Column<int>(type: "integer", nullable: true),
                    Minutes = table.Column<int>(type: "integer", nullable: true),
                    Books = table.Column<int>(type: "integer", nullable: true),
                    TimeZone = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reading_goals", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_reading_goals_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reading_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActiveBookId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReadingNumber = table.Column<int>(type: "integer", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PageCount = table.Column<int>(type: "integer", nullable: true),
                    RunningSince = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DurationSeconds = table.Column<int>(type: "integer", nullable: false),
                    StartProgress = table.Column<double>(type: "double precision", nullable: false),
                    EndProgress = table.Column<double>(type: "double precision", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reading_sessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_reading_sessions_active_books_ActiveBookId",
                        column: x => x.ActiveBookId,
                        principalTable: "active_books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "book_shelf_items",
                columns: table => new
                {
                    ShelfId = table.Column<Guid>(type: "uuid", nullable: false),
                    BookId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_book_shelf_items", x => new { x.ShelfId, x.BookId });
                    table.ForeignKey(
                        name: "FK_book_shelf_items_book_shelves_ShelfId",
                        column: x => x.ShelfId,
                        principalTable: "book_shelves",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_book_shelf_items_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_book_shelf_items_BookId",
                table: "book_shelf_items",
                column: "BookId");

            migrationBuilder.CreateIndex(
                name: "IX_book_shelves_UserId",
                table: "book_shelves",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_reading_sessions_ActiveBookId",
                table: "reading_sessions",
                column: "ActiveBookId");

            migrationBuilder.CreateIndex(
                name: "IX_reading_sessions_UserId",
                table: "reading_sessions",
                column: "UserId",
                unique: true,
                filter: "\"FinishedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_reading_sessions_UserId_FinishedAt",
                table: "reading_sessions",
                columns: new[] { "UserId", "FinishedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "book_readings");

            migrationBuilder.DropTable(
                name: "book_shelf_items");

            migrationBuilder.DropTable(
                name: "reading_goals");

            migrationBuilder.DropTable(
                name: "reading_sessions");

            migrationBuilder.DropTable(
                name: "book_shelves");

            migrationBuilder.DropColumn(
                name: "Pages",
                table: "reading_events");

            migrationBuilder.DropColumn(
                name: "ReadingNumber",
                table: "reading_events");

            migrationBuilder.DropColumn(
                name: "ReadingNumber",
                table: "active_books");
        }
    }
}
