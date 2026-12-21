using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class GoalCompletions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "GoalDay",
                table: "reading_sessions",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GoalSeconds",
                table: "reading_sessions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "goal_completions",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    PeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                    Target = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_goal_completions", x => new { x.UserId, x.Kind, x.PeriodStart });
                    table.ForeignKey(
                        name: "FK_goal_completions_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "goal_completions");

            migrationBuilder.DropColumn(
                name: "GoalDay",
                table: "reading_sessions");

            migrationBuilder.DropColumn(
                name: "GoalSeconds",
                table: "reading_sessions");
        }
    }
}
