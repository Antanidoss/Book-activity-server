using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class PublicEditions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PublicEditionId",
                table: "reader_files",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PublicEditionId",
                table: "books",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "public_editions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "text", nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_public_editions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_reader_files_PublicEditionId",
                table: "reader_files",
                column: "PublicEditionId");

            migrationBuilder.CreateIndex(
                name: "IX_books_PublicEditionId",
                table: "books",
                column: "PublicEditionId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_books_public_editions_PublicEditionId",
                table: "books",
                column: "PublicEditionId",
                principalTable: "public_editions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_reader_files_public_editions_PublicEditionId",
                table: "reader_files",
                column: "PublicEditionId",
                principalTable: "public_editions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_books_public_editions_PublicEditionId",
                table: "books");

            migrationBuilder.DropForeignKey(
                name: "FK_reader_files_public_editions_PublicEditionId",
                table: "reader_files");

            migrationBuilder.DropTable(
                name: "public_editions");

            migrationBuilder.DropIndex(
                name: "IX_reader_files_PublicEditionId",
                table: "reader_files");

            migrationBuilder.DropIndex(
                name: "IX_books_PublicEditionId",
                table: "books");

            migrationBuilder.DropColumn(
                name: "PublicEditionId",
                table: "reader_files");

            migrationBuilder.DropColumn(
                name: "PublicEditionId",
                table: "books");
        }
    }
}
