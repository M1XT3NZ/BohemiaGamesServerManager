using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BohemiaServerManager.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHeadlessClientModPresetEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsHeadlessClientSide",
                table: "ModPresetEntries",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsHeadlessClientSide",
                table: "ModPresetEntries");
        }
    }
}
