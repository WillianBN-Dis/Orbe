using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbe.Server.Migrations;

[DbContext(typeof(OrbeDb))]
[Migration("20261130000000_ManualAppointmentContact")]
public sealed class ManualAppointmentContact : Migration
{
 protected override void Up(MigrationBuilder migrationBuilder)=>
  migrationBuilder.AddColumn<string>(name:"ManualClientPhone",table:"Appointments",type:"text",nullable:true);

 protected override void Down(MigrationBuilder migrationBuilder)=>
  migrationBuilder.DropColumn(name:"ManualClientPhone",table:"Appointments");
}
