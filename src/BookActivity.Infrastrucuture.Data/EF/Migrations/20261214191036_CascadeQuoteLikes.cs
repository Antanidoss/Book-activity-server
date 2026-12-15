using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class CascadeQuoteLikes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_book_note_likes_book_notes_BookNoteId",
                table: "book_note_likes");

            migrationBuilder.AddForeignKey(
                name: "FK_book_note_likes_book_notes_BookNoteId",
                table: "book_note_likes",
                column: "BookNoteId",
                principalTable: "book_notes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_book_note_likes_book_notes_BookNoteId",
                table: "book_note_likes");

            migrationBuilder.AddForeignKey(
                name: "FK_book_note_likes_book_notes_BookNoteId",
                table: "book_note_likes",
                column: "BookNoteId",
                principalTable: "book_notes",
                principalColumn: "Id");
        }
    }
}
