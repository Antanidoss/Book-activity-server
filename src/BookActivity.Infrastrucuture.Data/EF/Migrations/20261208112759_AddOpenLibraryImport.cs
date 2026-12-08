using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class AddOpenLibraryImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CoverEditedByAdmin",
                table: "books",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "DescriptionEditedByAdmin",
                table: "books",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "OpenLibraryCoverId",
                table: "books",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TitleEditedByAdmin",
                table: "books",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "OpenLibraryAuthorKey",
                table: "authors",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "open_library_import_states",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    LastSuccess = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_open_library_import_states", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "open_library_records",
                columns: table => new
                {
                    WorkKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    BookId = table.Column<Guid>(type: "uuid", nullable: false),
                    EditionKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceTitle = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceDescription = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                    CoverId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_open_library_records", x => x.WorkKey);
                    table.ForeignKey(
                        name: "FK_open_library_records_books_BookId",
                        column: x => x.BookId,
                        principalTable: "books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "open_library_skipped_works",
                columns: table => new
                {
                    WorkKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_open_library_skipped_works", x => x.WorkKey);
                });

            migrationBuilder.CreateIndex(
                name: "IX_authors_OpenLibraryAuthorKey",
                table: "authors",
                column: "OpenLibraryAuthorKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_open_library_records_BookId",
                table: "open_library_records",
                column: "BookId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "open_library_import_states");

            migrationBuilder.DropTable(
                name: "open_library_records");

            migrationBuilder.DropTable(
                name: "open_library_skipped_works");

            migrationBuilder.DropIndex(
                name: "IX_authors_OpenLibraryAuthorKey",
                table: "authors");

            migrationBuilder.DropColumn(
                name: "CoverEditedByAdmin",
                table: "books");

            migrationBuilder.DropColumn(
                name: "DescriptionEditedByAdmin",
                table: "books");

            migrationBuilder.DropColumn(
                name: "OpenLibraryCoverId",
                table: "books");

            migrationBuilder.DropColumn(
                name: "TitleEditedByAdmin",
                table: "books");

            migrationBuilder.DropColumn(
                name: "OpenLibraryAuthorKey",
                table: "authors");
        }
    }
}
