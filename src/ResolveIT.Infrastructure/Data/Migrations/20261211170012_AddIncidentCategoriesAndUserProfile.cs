using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ResolveIT.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIncidentCategoriesAndUserProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Category",
                table: "Incidents",
                type: "nvarchar(100)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<Guid>(
                name: "CategoryId",
                table: "Incidents",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "Department",
                table: "AspNetUsers",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmployeeId",
                table: "AspNetUsers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IncidentCategories",
                columns: table => new
                {
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentCategories", x => x.CategoryId);
                    table.UniqueConstraint("AK_IncidentCategories_CategoryId_CategoryName", x => new { x.CategoryId, x.CategoryName });
                });

            migrationBuilder.InsertData(
                table: "IncidentCategories",
                columns: new[] { "CategoryId", "CategoryName", "Description", "IsActive" },
                values: new object[,]
                {
                    { new Guid("10000000-0000-0000-0000-000000000001"), "Application", "Application and software issues", true },
                    { new Guid("10000000-0000-0000-0000-000000000002"), "Database", "Database availability and performance", true },
                    { new Guid("10000000-0000-0000-0000-000000000003"), "Network", "Network connectivity and routing", true },
                    { new Guid("10000000-0000-0000-0000-000000000004"), "Infrastructure", "Servers, cloud, and infrastructure", true },
                    { new Guid("10000000-0000-0000-0000-000000000005"), "Security", "Security events and controls", true },
                    { new Guid("10000000-0000-0000-0000-000000000006"), "Hardware", "End-user and datacenter hardware", true },
                    { new Guid("10000000-0000-0000-0000-000000000007"), "Access Management", "Account and access requests", true }
                });

            // Preserve existing incident categories, including legacy labels outside the initial demo set.
            migrationBuilder.Sql("""
                INSERT INTO [IncidentCategories] ([CategoryId], [CategoryName], [Description], [IsActive])
                SELECT NEWID(), source.[Category], NULL, 1
                FROM (SELECT DISTINCT [Category] FROM [Incidents]) AS source
                WHERE NOT EXISTS
                (
                    SELECT 1 FROM [IncidentCategories] AS category
                    WHERE category.[CategoryName] = source.[Category]
                );

                UPDATE incident
                SET [CategoryId] = category.[CategoryId], [Category] = category.[CategoryName]
                FROM [Incidents] AS incident
                INNER JOIN [IncidentCategories] AS category ON category.[CategoryName] = incident.[Category];
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_CategoryId",
                table: "Incidents",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_CategoryId_Category",
                table: "Incidents",
                columns: new[] { "CategoryId", "Category" });

            migrationBuilder.CreateIndex(
                name: "IX_IncidentCategories_CategoryName",
                table: "IncidentCategories",
                column: "CategoryName",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Incidents_IncidentCategories_CategoryId_Category",
                table: "Incidents",
                columns: new[] { "CategoryId", "Category" },
                principalTable: "IncidentCategories",
                principalColumns: new[] { "CategoryId", "CategoryName" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Incidents_IncidentCategories_CategoryId_Category",
                table: "Incidents");

            migrationBuilder.DropTable(
                name: "IncidentCategories");

            migrationBuilder.DropIndex(
                name: "IX_Incidents_CategoryId",
                table: "Incidents");

            migrationBuilder.DropIndex(
                name: "IX_Incidents_CategoryId_Category",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "Department",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "EmployeeId",
                table: "AspNetUsers");

            migrationBuilder.AlterColumn<string>(
                name: "Category",
                table: "Incidents",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)");
        }
    }
}
