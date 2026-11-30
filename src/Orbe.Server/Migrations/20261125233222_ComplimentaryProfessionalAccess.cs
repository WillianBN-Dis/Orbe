using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbe.Server.Migrations
{
    /// <inheritdoc />
    public partial class ComplimentaryProfessionalAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ComplimentaryOwnerId",
                table: "Settings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ComplimentaryRevokedAt",
                table: "Settings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Settings_ComplimentaryOwnerId",
                table: "Settings",
                column: "ComplimentaryOwnerId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Settings_ComplimentaryOwnerId",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "ComplimentaryOwnerId",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "ComplimentaryRevokedAt",
                table: "Settings");
        }
    }
}
