using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class SeparateDescriptionTranslationLabel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDescriptionMachineTranslated",
                table: "books",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""
                UPDATE books AS b
                SET "Description" = substr(b."Description", length(E'Машинный перевод\n\n') + 1),
                    "IsDescriptionMachineTranslated" = TRUE
                FROM open_library_records AS r
                WHERE b."Id" = r."BookId" AND NOT b."DescriptionEditedByAdmin"
                  AND r."TranslationOriginal" IS NOT NULL AND b."Description" = r."SourceDescription"
                  AND starts_with(r."SourceDescription", E'Машинный перевод\n\n');

                UPDATE open_library_records
                SET "SourceDescription" = substr("SourceDescription", length(E'Машинный перевод\n\n') + 1)
                WHERE "TranslationOriginal" IS NOT NULL AND starts_with("SourceDescription", E'Машинный перевод\n\n');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE books
                SET "Description" = E'Машинный перевод\n\n' || "Description"
                WHERE "IsDescriptionMachineTranslated";

                UPDATE open_library_records
                SET "SourceDescription" = E'Машинный перевод\n\n' || "SourceDescription"
                WHERE "TranslationOriginal" IS NOT NULL;
                """);

            migrationBuilder.DropColumn(
                name: "IsDescriptionMachineTranslated",
                table: "books");
        }
    }
}
