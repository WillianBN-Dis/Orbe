using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbe.Server.Migrations;

[DbContext(typeof(OrbeDb))]
[Migration("20261129010000_KiwifyCheckout")]
public sealed class KiwifyCheckout : Migration
{
 protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
  CREATE TABLE "KiwifyCheckouts" (
   "Reference" uuid PRIMARY KEY,
   "BusinessId" integer NOT NULL REFERENCES "Settings" ("Id"),
   "UserId" text NOT NULL REFERENCES "AspNetUsers" ("Id"),
   "PlanId" text NOT NULL,
   "ExpiresAt" timestamptz NOT NULL,
   "SubscriptionId" uuid UNIQUE
  );
  CREATE INDEX ON "KiwifyCheckouts" ("BusinessId") WHERE "SubscriptionId" IS NOT NULL;
  """);
 protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.DropTable("KiwifyCheckouts");
}
