using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbe.Server.Migrations;

[DbContext(typeof(OrbeDb))]
[Migration("20261129020000_KiwifyProductMapping")]
public sealed class KiwifyProductMapping : Migration
{
 protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
  ALTER TABLE "KiwifyWebhookEvents" ADD COLUMN "ProductId" uuid;
  ALTER TABLE "KiwifyCheckouts" ADD COLUMN "ProductId" uuid;
  ALTER TABLE "KiwifyCheckouts" ALTER COLUMN "PlanId" DROP NOT NULL;
  """);

 protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
  ALTER TABLE "KiwifyCheckouts" ALTER COLUMN "PlanId" SET NOT NULL;
  ALTER TABLE "KiwifyCheckouts" DROP COLUMN "ProductId";
  ALTER TABLE "KiwifyWebhookEvents" DROP COLUMN "ProductId";
  """);
}
