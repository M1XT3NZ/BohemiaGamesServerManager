using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BohemiaServerManager.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddServerKeySyncSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomKeysDirectory",
                table: "GameServers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ModKeySyncMode",
                table: "GameServers",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CustomKeysDirectory",
                table: "GameServers");

            migrationBuilder.DropColumn(
                name: "ModKeySyncMode",
                table: "GameServers");
        }
    }
}
