using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbe.Server.Migrations;

[DbContext(typeof(OrbeDb))]
[Migration("20261129030000_KiwifyRecovery")]
public sealed class KiwifyRecovery : Migration
{
 protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
  ALTER TABLE "KiwifyWebhookEvents" ADD COLUMN "BuyerEmailKey" varchar(64);
  CREATE INDEX "IX_KiwifyWebhookEvents_Buyer" ON "KiwifyWebhookEvents" ("BuyerEmailKey","ProductId")
   WHERE "BuyerEmailKey" IS NOT NULL;
  """);
 protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
  ALTER TABLE "KiwifyWebhookEvents" DROP COLUMN "BuyerEmailKey";
  """);
}
