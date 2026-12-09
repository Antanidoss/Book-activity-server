using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class SeparateDescriptionTranslationLabel : Migration
    {
        private const string PrefixSql = """E'Машинный перевод\n\n'""";
        private const int LegacyDescriptionLimit = 5000;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDescriptionMachineTranslated",
                table: "books",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql($"""
                UPDATE books AS b
                SET "Description" = CASE WHEN starts_with(b."Description", {PrefixSql})
                        THEN substr(b."Description", length({PrefixSql}) + 1) ELSE b."Description" END,
                    "IsDescriptionMachineTranslated" = TRUE
                FROM open_library_records AS r
                WHERE b."Id" = r."BookId" AND NOT b."DescriptionEditedByAdmin"
                  AND r."TranslationOriginal" IS NOT NULL AND b."Description" = r."SourceDescription";

                UPDATE open_library_records
                SET "SourceDescription" = substr("SourceDescription", length({PrefixSql}) + 1)
                WHERE "TranslationOriginal" IS NOT NULL AND starts_with("SourceDescription", {PrefixSql});
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Keep the full text when the legacy prefix cannot fit. TranslationOriginal retains its provenance.
            migrationBuilder.Sql($"""
                UPDATE books
                SET "Description" = {PrefixSql} || "Description"
                WHERE "IsDescriptionMachineTranslated"
                  AND length("Description") + length({PrefixSql}) <= {LegacyDescriptionLimit};

                UPDATE open_library_records
                SET "SourceDescription" = {PrefixSql} || "SourceDescription"
                WHERE "TranslationOriginal" IS NOT NULL
                  AND length("SourceDescription") + length({PrefixSql}) <= {LegacyDescriptionLimit};
                """);

            migrationBuilder.DropColumn(
                name: "IsDescriptionMachineTranslated",
                table: "books");
        }
    }
}
