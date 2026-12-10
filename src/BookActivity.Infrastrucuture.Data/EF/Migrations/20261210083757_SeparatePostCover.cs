using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookActivity.Infrastructure.Data.EF.Migrations
{
    /// <inheritdoc />
    public partial class SeparatePostCover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Content",
                table: "posts",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(30000)",
                oldMaxLength: 30000);

            migrationBuilder.AddColumn<string>(
                name: "CoverContentType",
                table: "posts",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "CoverData",
                table: "posts",
                type: "bytea",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE posts p SET "CoverData" = i."Data", "CoverContentType" = i."ContentType"
                FROM post_images i WHERE i."PostId" = p."Id" AND i."Position" = p."CoverIndex";

                UPDATE posts p SET "Content" = left(rtrim(p."Content", E' \t\r\n'), -1) || ',' || images.blocks || ']'
                FROM (
                    SELECT "PostId", string_agg('{"imageIndex":' || "Position" || '}', ',' ORDER BY "Position") AS blocks
                    FROM post_images GROUP BY "PostId"
                ) images WHERE images."PostId" = p."Id";
                """);

            migrationBuilder.DropColumn(
                name: "CoverIndex",
                table: "posts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CoverIndex",
                table: "posts",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE posts p SET "Content" = (
                    SELECT '[' || string_agg(part::text, ',' ORDER BY n) || ']'
                    FROM json_array_elements(p."Content"::json) WITH ORDINALITY AS parts(part, n)
                    WHERE part->'imageIndex' IS NULL
                ) WHERE EXISTS (SELECT 1 FROM post_images i WHERE i."PostId" = p."Id");

                UPDATE posts p SET "CoverIndex" = COALESCE(
                    (SELECT min("Position") FROM post_images WHERE "PostId" = p."Id" AND "Data" = p."CoverData"),
                    (SELECT COALESCE(max("Position"), -1) + 1 FROM post_images WHERE "PostId" = p."Id")
                ) WHERE "CoverData" IS NOT NULL;
                INSERT INTO post_images ("PostId", "Position", "ContentType", "Data")
                SELECT "Id", "CoverIndex", "CoverContentType", "CoverData" FROM posts WHERE "CoverIndex" IS NOT NULL
                ON CONFLICT ("PostId", "Position") DO NOTHING;
                """);

            migrationBuilder.DropColumn(
                name: "CoverContentType",
                table: "posts");

            migrationBuilder.DropColumn(
                name: "CoverData",
                table: "posts");

            migrationBuilder.AlterColumn<string>(
                name: "Content",
                table: "posts",
                type: "character varying(30000)",
                maxLength: 30000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");
        }
    }
}
