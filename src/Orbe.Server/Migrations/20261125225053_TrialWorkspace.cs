using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbe.Server.Migrations
{
    /// <inheritdoc />
    public partial class TrialWorkspace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AgendaLimit",
                table: "Settings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrialOwnerId",
                table: "Settings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrialPlan",
                table: "Settings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TrialUntil",
                table: "Settings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Settings_TrialOwnerId_TrialPlan",
                table: "Settings",
                columns: new[] { "TrialOwnerId", "TrialPlan" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Settings_TrialOwnerId_TrialPlan",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "AgendaLimit",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "TrialOwnerId",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "TrialPlan",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "TrialUntil",
                table: "Settings");
        }
    }
}
