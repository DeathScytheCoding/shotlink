using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shotlink.Core.Migrations
{
    /// <inheritdoc />
    public partial class _005_Shot_Order : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Order",
                table: "Shots",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // Seed existing rows from the previous implicit ordering (CreatedAt, then Id as a
            // tiebreaker) so upgrading preserves the visible shot order. Zero-based, gap-free.
            migrationBuilder.Sql(
                """
                UPDATE "Shots" SET "Order" = (
                    SELECT COUNT(*) FROM "Shots" AS o
                    WHERE o."CreatedAt" < "Shots"."CreatedAt"
                       OR (o."CreatedAt" = "Shots"."CreatedAt" AND o."Id" < "Shots"."Id"));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Order",
                table: "Shots");
        }
    }
}
