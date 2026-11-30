using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbe.Server.Migrations
{
    /// <inheritdoc />
    public partial class ClientCards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ClientCardId",
                table: "Appointments",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClientCards",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    BusinessId = table.Column<int>(type: "integer", nullable: false),
                    EmployeeId = table.Column<string>(type: "text", nullable: false),
                    ClientId = table.Column<string>(type: "text", nullable: true),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Phone = table.Column<string>(type: "text", nullable: true),
                    Workplace = table.Column<string>(type: "text", nullable: true),
                    Observations = table.Column<string>(type: "text", nullable: true),
                    Archived = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedBy = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientCards", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClientCards_AspNetUsers_ClientId",
                        column: x => x.ClientId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClientCards_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Appointments_ClientCardId",
                table: "Appointments",
                column: "ClientCardId");

            migrationBuilder.CreateIndex(
                name: "IX_ClientCards_ClientId",
                table: "ClientCards",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ClientCards_EmployeeId_ClientId",
                table: "ClientCards",
                columns: new[] { "EmployeeId", "ClientId" },
                unique: true);

            migrationBuilder.Sql("""
                INSERT INTO "ClientCards" ("Id","BusinessId","EmployeeId","ClientId","Name","Phone","Archived","UpdatedBy","UpdatedAt","Version")
                SELECT replace(gen_random_uuid()::text,'-',''),r."BusinessId",r."EmployeeId",r."ClientId",u."FullName",u."PhoneNumber",false,'',now(),gen_random_uuid()
                FROM "ClientRelationships" r JOIN "AspNetUsers" u ON u."Id"=r."ClientId";

                UPDATE "Appointments" a SET "ClientCardId"=c."Id"
                FROM "ClientCards" c
                WHERE a."BusinessId"=c."BusinessId" AND a."EmployeeId"=c."EmployeeId" AND a."ClientId"=c."ClientId";
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_Appointments_ClientCards_ClientCardId",
                table: "Appointments",
                column: "ClientCardId",
                principalTable: "ClientCards",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Appointments_ClientCards_ClientCardId",
                table: "Appointments");

            migrationBuilder.DropTable(
                name: "ClientCards");

            migrationBuilder.DropIndex(
                name: "IX_Appointments_ClientCardId",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "ClientCardId",
                table: "Appointments");
        }
    }
}
