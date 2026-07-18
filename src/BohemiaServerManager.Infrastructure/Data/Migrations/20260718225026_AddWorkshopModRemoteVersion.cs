using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BohemiaServerManager.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkshopModRemoteVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RemoteVersion",
                table: "WorkshopMods",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RemoteVersion",
                table: "WorkshopMods");
        }
    }
}
