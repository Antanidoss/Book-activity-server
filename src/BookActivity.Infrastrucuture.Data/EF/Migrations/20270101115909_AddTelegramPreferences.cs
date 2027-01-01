using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class AddTelegramPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "telegram_preferences",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Notifications = table.Column<bool>(type: "boolean", nullable: false),
                    Reminders = table.Column<bool>(type: "boolean", nullable: false),
                    Weekly = table.Column<bool>(type: "boolean", nullable: false),
                    NotificationsSinceUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastNotificationUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastReminderUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastWeeklyUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_telegram_preferences", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_telegram_preferences_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // The API role may unlink Telegram without gaining DELETE on other identity providers.
            migrationBuilder.Sql("""
                CREATE VIEW public.telegram_logins AS
                SELECT "UserId", "ProviderKey" FROM public.user_logins WHERE "LoginProvider" = 'Telegram';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW public.telegram_logins;");
            migrationBuilder.DropTable(
                name: "telegram_preferences");
        }
    }
}
