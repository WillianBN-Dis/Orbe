using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbe.Server.Migrations;

[DbContext(typeof(OrbeDb))]
[Migration("20261129050000_KiwifyDirectProfessional")]
public sealed class KiwifyDirectProfessional : Migration
{
 protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
  ALTER TABLE "KiwifyCheckouts" ALTER COLUMN "BusinessId" DROP NOT NULL;
  """);
 protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
  ALTER TABLE "KiwifyCheckouts" ALTER COLUMN "BusinessId" SET NOT NULL;
  """);
}
