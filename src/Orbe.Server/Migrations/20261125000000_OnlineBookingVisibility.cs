using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbe.Server.Migrations;

[DbContext(typeof(OrbeDb))]
[Migration("20261125000000_OnlineBookingVisibility")]
public sealed class OnlineBookingVisibility : Migration
{
 protected override void Up(MigrationBuilder migrationBuilder)
 {
  migrationBuilder.AddColumn<bool>(name:"AcceptsOnlineBookings",table:"Employees",type:"boolean",nullable:false,defaultValue:true);
  migrationBuilder.AddColumn<bool>(name:"ListedInDirectory",table:"Settings",type:"boolean",nullable:false,defaultValue:true);
 }

 protected override void Down(MigrationBuilder migrationBuilder)
 {
  migrationBuilder.DropColumn(name:"AcceptsOnlineBookings",table:"Employees");
  migrationBuilder.DropColumn(name:"ListedInDirectory",table:"Settings");
 }
}
