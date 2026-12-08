using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class ImproveOpenLibraryImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RetryAfter",
                table: "open_library_skipped_works",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LeaseId",
                table: "open_library_import_states",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LeaseUntil",
                table: "open_library_import_states",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttempt",
                table: "open_library_import_states",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PendingCount",
                table: "open_library_import_states",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RetryAfter",
                table: "open_library_skipped_works");

            migrationBuilder.DropColumn(
                name: "LeaseId",
                table: "open_library_import_states");

            migrationBuilder.DropColumn(
                name: "LeaseUntil",
                table: "open_library_import_states");

            migrationBuilder.DropColumn(
                name: "NextAttempt",
                table: "open_library_import_states");

            migrationBuilder.DropColumn(
                name: "PendingCount",
                table: "open_library_import_states");
        }
    }
}
