using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Orbe.Server.Migrations;

[DbContext(typeof(OrbeDb))]
[Migration("20261129040000_DirectoryListingType")]
public sealed class DirectoryListingType : Migration
{
 protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.AddColumn<bool>(
  name:"IndependentListing",table:"Settings",type:"boolean",nullable:false,defaultValue:false);

 protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.DropColumn("IndependentListing","Settings");
}
