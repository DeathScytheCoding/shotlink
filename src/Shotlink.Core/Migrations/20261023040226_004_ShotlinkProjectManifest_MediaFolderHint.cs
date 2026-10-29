using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shotlink.Core.Migrations
{
    /// <inheritdoc />
    public partial class _004_ShotlinkProjectManifest_MediaFolderHint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MediaFolderHint",
                table: "ProjectManifests",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MediaFolderHint",
                table: "ProjectManifests");
        }
    }
}
