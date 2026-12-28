using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveIT.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIncidentIntelligence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAtUtc",
                table: "ProblemRecords",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovedByUserId",
                table: "ProblemRecords",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsApproved",
                table: "ProblemRecords",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Sharing",
                table: "ProblemRecords",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Application",
                table: "Incidents",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ErrorMessage",
                table: "Incidents",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDemoData",
                table: "Incidents",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "RootCause",
                table: "Incidents",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TroubleshootingSteps",
                table: "Incidents",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContentVersion",
                table: "AIIndexedRecords",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                table: "AIIndexedRecords",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Redaction",
                table: "AIIndexedRecords",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovedAtUtc",
                table: "ProblemRecords");

            migrationBuilder.DropColumn(
                name: "ApprovedByUserId",
                table: "ProblemRecords");

            migrationBuilder.DropColumn(
                name: "IsApproved",
                table: "ProblemRecords");

            migrationBuilder.DropColumn(
                name: "Sharing",
                table: "ProblemRecords");

            migrationBuilder.DropColumn(
                name: "Application",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "ErrorMessage",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "IsDemoData",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "RootCause",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "TroubleshootingSteps",
                table: "Incidents");

            migrationBuilder.DropColumn(
                name: "ContentVersion",
                table: "AIIndexedRecords");

            migrationBuilder.DropColumn(
                name: "LastError",
                table: "AIIndexedRecords");

            migrationBuilder.DropColumn(
                name: "Redaction",
                table: "AIIndexedRecords");
        }
    }
}
