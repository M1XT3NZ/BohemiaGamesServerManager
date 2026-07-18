using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BohemiaServerManager.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSchedulerExecutionState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LastResult",
                table: "ScheduledTasks",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastRunAt",
                table: "ScheduledTasks",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextRunAt",
                table: "ScheduledTasks",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastResult",
                table: "ScheduledTasks");

            migrationBuilder.DropColumn(
                name: "LastRunAt",
                table: "ScheduledTasks");

            migrationBuilder.DropColumn(
                name: "NextRunAt",
                table: "ScheduledTasks");
        }
    }
}
