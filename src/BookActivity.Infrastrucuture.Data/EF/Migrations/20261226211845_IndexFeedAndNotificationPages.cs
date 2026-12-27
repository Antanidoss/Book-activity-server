using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class IndexFeedAndNotificationPages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_notifications_ToUserId",
                table: "notifications");

            migrationBuilder.CreateIndex(
                name: "IX_posts_TimeOfCreation_Id",
                table: "posts",
                columns: new[] { "TimeOfCreation", "Id" },
                descending: new[] { true, false });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_ToUserId_TimeOfCreation_Id",
                table: "notifications",
                columns: new[] { "ToUserId", "TimeOfCreation", "Id" },
                descending: new[] { false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_book_opinions_TimeOfCreation_Id",
                table: "book_opinions",
                columns: new[] { "TimeOfCreation", "Id" },
                descending: new[] { true, false });

            migrationBuilder.CreateIndex(
                name: "IX_book_notes_TimeOfCreation_Id",
                table: "book_notes",
                columns: new[] { "TimeOfCreation", "Id" },
                descending: new[] { true, false },
                filter: "\"IsQuote\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_posts_TimeOfCreation_Id",
                table: "posts");

            migrationBuilder.DropIndex(
                name: "IX_notifications_ToUserId_TimeOfCreation_Id",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "IX_book_opinions_TimeOfCreation_Id",
                table: "book_opinions");

            migrationBuilder.DropIndex(
                name: "IX_book_notes_TimeOfCreation_Id",
                table: "book_notes");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_ToUserId",
                table: "notifications",
                column: "ToUserId");
        }
    }
}
