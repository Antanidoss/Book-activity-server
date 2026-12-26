using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class TrackOpenLibraryArrivals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DiscoveryBefore",
                table: "open_library_import_states",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DiscoveryHead",
                table: "open_library_import_states",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DiscoverySince",
                table: "open_library_import_states",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DiscoveryBefore",
                table: "open_library_import_states");

            migrationBuilder.DropColumn(
                name: "DiscoveryHead",
                table: "open_library_import_states");

            migrationBuilder.DropColumn(
                name: "DiscoverySince",
                table: "open_library_import_states");
        }
    }
}
