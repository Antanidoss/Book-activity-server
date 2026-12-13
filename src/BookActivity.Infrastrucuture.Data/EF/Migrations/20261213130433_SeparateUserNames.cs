using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class SeparateUserNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FirstName",
                table: "users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastName",
                table: "users",
                type: "text",
                nullable: true);

            migrationBuilder.Sql("""
                DROP INDEX "UserNameIndex";
                UPDATE users SET "FirstName" = "UserName",
                    "UserName" = 'user_' || replace("Id"::text, '-', ''),
                    "NormalizedUserName" = upper('user_' || replace("Id"::text, '-', ''));
                CREATE UNIQUE INDEX "UserNameIndex" ON users ("NormalizedUserName");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FirstName",
                table: "users");

            migrationBuilder.DropColumn(
                name: "LastName",
                table: "users");
        }
    }
}
