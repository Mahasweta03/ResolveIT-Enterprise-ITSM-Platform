using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveIT.Infrastructure.Data.Migrations;

public partial class AllowIncidentCategoryRename : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Incidents_IncidentCategories_CategoryId_Category",
            table: "Incidents");

        migrationBuilder.DropIndex(
            name: "IX_Incidents_CategoryId_Category",
            table: "Incidents");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_IncidentCategories_CategoryId_CategoryName",
            table: "IncidentCategories");

        migrationBuilder.AddForeignKey(
            name: "FK_Incidents_IncidentCategories_CategoryId",
            table: "Incidents",
            column: "CategoryId",
            principalTable: "IncidentCategories",
            principalColumn: "CategoryId",
            onDelete: ReferentialAction.Restrict);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Incidents_IncidentCategories_CategoryId",
            table: "Incidents");

        migrationBuilder.AddUniqueConstraint(
            name: "AK_IncidentCategories_CategoryId_CategoryName",
            table: "IncidentCategories",
            columns: new[] { "CategoryId", "CategoryName" });

        migrationBuilder.CreateIndex(
            name: "IX_Incidents_CategoryId_Category",
            table: "Incidents",
            columns: new[] { "CategoryId", "Category" });

        migrationBuilder.AddForeignKey(
            name: "FK_Incidents_IncidentCategories_CategoryId_Category",
            table: "Incidents",
            columns: new[] { "CategoryId", "Category" },
            principalTable: "IncidentCategories",
            principalColumns: new[] { "CategoryId", "CategoryName" },
            onDelete: ReferentialAction.Restrict);
    }
}
