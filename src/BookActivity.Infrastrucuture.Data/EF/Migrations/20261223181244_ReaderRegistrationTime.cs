using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class ReaderRegistrationTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RegisteredAt",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RegisteredAt",
                table: "users");
        }
    }
}
