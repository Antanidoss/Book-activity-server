using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceEditorialFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CoverEditedByAdmin",
                table: "books");

            migrationBuilder.DropColumn(
                name: "DescriptionEditedByAdmin",
                table: "books");

            migrationBuilder.DropColumn(
                name: "TitleEditedByAdmin",
                table: "books");

            migrationBuilder.AddColumn<Guid>(
                name: "LastEditedByAdminId",
                table: "books",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastEditedByAdminId",
                table: "books");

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

            migrationBuilder.AddColumn<bool>(
                name: "TitleEditedByAdmin",
                table: "books",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }
    }
}
