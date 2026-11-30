using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbe.Server.Migrations;

[DbContext(typeof(OrbeDb))]
[Migration("20261129000000_KiwifyWebhookEvents")]
public sealed class KiwifyWebhookEvents : Migration
{
 protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
  CREATE TABLE "KiwifyWebhookEvents" (
   "OrderId" uuid NOT NULL,
   "Kind" varchar(128) NOT NULL,
   "SubscriptionId" uuid NOT NULL,
   "PlanId" varchar(128),
   "OrderStatus" varchar(128),
   "AccessUntil" timestamptz,
   "ReceivedAt" timestamptz NOT NULL,
   PRIMARY KEY ("OrderId","Kind")
  );
  CREATE INDEX "IX_KiwifyWebhookEvents_Subscription" ON "KiwifyWebhookEvents" ("SubscriptionId");
  """);

 protected override void Down(MigrationBuilder migrationBuilder)=>
  migrationBuilder.DropTable("KiwifyWebhookEvents");
}
