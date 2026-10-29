using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shotlink.Core.Migrations
{
    /// <inheritdoc />
    public partial class _0002_FileEntry_RelativePathHint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RelativePathHint",
                table: "FileEntries",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RelativePathHint",
                table: "FileEntries");
        }
    }
}
