using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbe.Server.Migrations;

[DbContext(typeof(OrbeDb))]
[Migration("20261130010000_ProfessionalBookingRules")]
public sealed class ProfessionalBookingRules : Migration
{
 protected override void Up(MigrationBuilder migrationBuilder)
 {
  migrationBuilder.AddColumn<int>(name:"AppointmentGapMinutes",table:"Employees",type:"integer",nullable:false,defaultValue:0);
  migrationBuilder.AddColumn<int>(name:"CancellationNoticeHours",table:"Employees",type:"integer",nullable:true);
  migrationBuilder.AddColumn<int>(name:"RescheduleNoticeHours",table:"Employees",type:"integer",nullable:true);
 }

 protected override void Down(MigrationBuilder migrationBuilder)
 {
  migrationBuilder.DropColumn(name:"AppointmentGapMinutes",table:"Employees");
  migrationBuilder.DropColumn(name:"CancellationNoticeHours",table:"Employees");
  migrationBuilder.DropColumn(name:"RescheduleNoticeHours",table:"Employees");
 }
}
