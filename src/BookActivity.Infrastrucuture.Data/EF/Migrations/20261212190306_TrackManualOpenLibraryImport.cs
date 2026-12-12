using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class TrackManualOpenLibraryImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsManualCycle",
                table: "open_library_import_states",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "open_library_manual_run",
                columns: table => new
                {
                    JobId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_open_library_manual_run", x => x.JobId);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "open_library_manual_run");

            migrationBuilder.DropColumn(
                name: "IsManualCycle",
                table: "open_library_import_states");
        }
    }
}
