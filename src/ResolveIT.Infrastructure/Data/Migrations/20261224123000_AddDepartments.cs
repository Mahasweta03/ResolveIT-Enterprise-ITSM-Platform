using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ResolveIT.Infrastructure.Data;

#nullable disable

namespace ResolveIT.Infrastructure.Data.Migrations;

[DbContext(typeof(ResolveItDbContext))]
[Migration("20261224123000_AddDepartments")]
public sealed class AddDepartments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Departments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Departments", item => item.Id));
        migrationBuilder.CreateIndex(name: "IX_Departments_Name", table: "Departments", column: "Name", unique: true);
        migrationBuilder.AddColumn<Guid>(name: "DepartmentId", table: "AspNetUsers", type: "uniqueidentifier", nullable: true);
        migrationBuilder.Sql("""
            INSERT INTO [Departments] ([Id], [Name], [IsActive], [CreatedAtUtc], [UpdatedAtUtc])
            SELECT NEWID(), LTRIM(RTRIM([Department])), 1, SYSUTCDATETIME(), SYSUTCDATETIME()
            FROM [AspNetUsers]
            WHERE NULLIF(LTRIM(RTRIM([Department])), N'') IS NOT NULL
            GROUP BY LTRIM(RTRIM([Department]));
            UPDATE [u] SET [DepartmentId] = [d].[Id]
            FROM [AspNetUsers] AS [u]
            INNER JOIN [Departments] AS [d] ON [d].[Name] = LTRIM(RTRIM([u].[Department]));
            """);
        migrationBuilder.CreateIndex(name: "IX_AspNetUsers_DepartmentId", table: "AspNetUsers", column: "DepartmentId");
        migrationBuilder.AddForeignKey(name: "FK_AspNetUsers_Departments_DepartmentId", table: "AspNetUsers", column: "DepartmentId", principalTable: "Departments", principalColumn: "Id", onDelete: ReferentialAction.SetNull);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(name: "FK_AspNetUsers_Departments_DepartmentId", table: "AspNetUsers");
        migrationBuilder.DropIndex(name: "IX_AspNetUsers_DepartmentId", table: "AspNetUsers");
        migrationBuilder.DropColumn(name: "DepartmentId", table: "AspNetUsers");
        migrationBuilder.DropTable(name: "Departments");
    }
}
