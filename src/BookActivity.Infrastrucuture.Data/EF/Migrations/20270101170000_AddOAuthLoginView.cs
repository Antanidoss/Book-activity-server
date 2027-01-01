using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BookActivity.Infrastructure.Data.EF.Migrations;

[DbContext(typeof(BookActivityContext))]
[Migration("20270101170000_AddOAuthLoginView")]
public sealed class AddOAuthLoginView : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE VIEW public.oauth_logins AS
            SELECT "UserId", "LoginProvider", "ProviderKey" FROM public.user_logins
            WHERE "LoginProvider" IN ('Google', 'Yandex');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP VIEW public.oauth_logins;");
    }
}
