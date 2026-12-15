using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class TrackPdfPagesAndCascadeReviewReactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_book_opinion_dislikes_book_opinions_BookId_UserIdOpinion",
                table: "book_opinion_dislikes");

            migrationBuilder.DropForeignKey(
                name: "FK_book_opinion_likes_book_opinions_BookId_UserIdOpinion",
                table: "book_opinion_likes");

            migrationBuilder.AddColumn<int>(
                name: "FarthestPageRead",
                table: "reader_files",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Earlier versions retained a book-wide fraction and the last position in the file.
            migrationBuilder.Sql("""
                UPDATE reader_files AS f
                SET "FarthestPageRead" = LEAST(f."PageCount", GREATEST(0,
                    CEIL(f."PageCount" * a."ReadingFraction" - 1e-9),
                    SUBSTRING(f."Position" FROM '^page:[[:space:]]*[+]?([0-9]+)[[:space:]]*$')::numeric))::integer
                FROM active_books AS a
                WHERE a."Id" = f."ActiveBookId" AND f."PageCount" > 0;
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_book_opinion_dislikes_book_opinions_BookId_UserIdOpinion",
                table: "book_opinion_dislikes",
                columns: new[] { "BookId", "UserIdOpinion" },
                principalTable: "book_opinions",
                principalColumns: new[] { "BookId", "UserId" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_book_opinion_likes_book_opinions_BookId_UserIdOpinion",
                table: "book_opinion_likes",
                columns: new[] { "BookId", "UserIdOpinion" },
                principalTable: "book_opinions",
                principalColumns: new[] { "BookId", "UserId" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_book_opinion_dislikes_book_opinions_BookId_UserIdOpinion",
                table: "book_opinion_dislikes");

            migrationBuilder.DropForeignKey(
                name: "FK_book_opinion_likes_book_opinions_BookId_UserIdOpinion",
                table: "book_opinion_likes");

            migrationBuilder.DropColumn(
                name: "FarthestPageRead",
                table: "reader_files");

            migrationBuilder.AddForeignKey(
                name: "FK_book_opinion_dislikes_book_opinions_BookId_UserIdOpinion",
                table: "book_opinion_dislikes",
                columns: new[] { "BookId", "UserIdOpinion" },
                principalTable: "book_opinions",
                principalColumns: new[] { "BookId", "UserId" });

            migrationBuilder.AddForeignKey(
                name: "FK_book_opinion_likes_book_opinions_BookId_UserIdOpinion",
                table: "book_opinion_likes",
                columns: new[] { "BookId", "UserIdOpinion" },
                principalTable: "book_opinions",
                principalColumns: new[] { "BookId", "UserId" });
        }
    }
}
