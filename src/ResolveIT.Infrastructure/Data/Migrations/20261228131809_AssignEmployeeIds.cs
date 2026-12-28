using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveIT.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AssignEmployeeIds : Migration
    {
        // IDs that were typed in earlier stay, unless two accounts have the same one: then the oldest account keeps it.
        // All other accounts get a number in the order in which they were created.
        private const string NumberExistingAccounts = """
            UPDATE AspNetUsers SET EmployeeId = NULLIF(LTRIM(RTRIM(EmployeeId)), '');
            WITH same AS (SELECT EmployeeId, ROW_NUMBER() OVER (PARTITION BY EmployeeId ORDER BY CreatedAtUtc, Id) AS Position
                FROM AspNetUsers WHERE EmployeeId IS NOT NULL)
            UPDATE same SET EmployeeId = NULL WHERE Position > 1;

            DECLARE @last int = (SELECT ISNULL(MAX(Number), 1000) FROM (SELECT TRY_CAST(SUBSTRING(EmployeeId, 5, 9) AS int) AS Number
                FROM AspNetUsers WHERE EmployeeId LIKE 'EMP-%' AND LEN(EmployeeId) <= 13) typed WHERE Number >= 1000);
            WITH missing AS (SELECT EmployeeId, ROW_NUMBER() OVER (ORDER BY CreatedAtUtc, Id) AS Position FROM AspNetUsers WHERE EmployeeId IS NULL)
            UPDATE missing SET EmployeeId = CONCAT('EMP-', @last + Position);
            SET @last += @@ROWCOUNT;

            DECLARE @restart nvarchar(100) = CONCAT('ALTER SEQUENCE EmployeeNumbers RESTART WITH ', @last + 1);
            EXEC(@restart);
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "EmployeeNumbers",
                startValue: 1001L);

            // SQL Server otherwise skips up to 50 numbers when it restarts unexpectedly.
            migrationBuilder.Sql("ALTER SEQUENCE EmployeeNumbers NO CACHE;");
            migrationBuilder.Sql(NumberExistingAccounts);

            migrationBuilder.AlterColumn<string>(
                name: "EmployeeId",
                table: "AspNetUsers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValueSql: "CONCAT('EMP-', NEXT VALUE FOR EmployeeNumbers)",
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_EmployeeId",
                table: "AspNetUsers",
                column: "EmployeeId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_EmployeeId",
                table: "AspNetUsers");

            migrationBuilder.AlterColumn<string>(
                name: "EmployeeId",
                table: "AspNetUsers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldDefaultValueSql: "CONCAT('EMP-', NEXT VALUE FOR EmployeeNumbers)");

            migrationBuilder.DropSequence(
                name: "EmployeeNumbers");
        }
    }
}
