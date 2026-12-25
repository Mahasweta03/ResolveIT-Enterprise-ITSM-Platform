using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ResolveIT.Infrastructure.Data;

#nullable disable

namespace ResolveIT.Infrastructure.Data.Migrations;

[DbContext(typeof(ResolveItDbContext))]
[Migration("20261224120000_AddJobTitleToUsers")]
public sealed class AddJobTitleToUsers : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "JobTitle", table: "AspNetUsers", type: "nvarchar(120)", maxLength: 120, nullable: true);
        migrationBuilder.AddColumn<bool>(name: "MustChangePassword", table: "AspNetUsers", type: "bit", nullable: false, defaultValue: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "JobTitle", table: "AspNetUsers");
        migrationBuilder.DropColumn(name: "MustChangePassword", table: "AspNetUsers");
    }
}
