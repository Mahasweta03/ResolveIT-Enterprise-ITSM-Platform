using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ResolveIT.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIncidentAssignmentsAndJobCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Name",
                table: "Teams",
                newName: "TeamName");

            migrationBuilder.RenameColumn(
                name: "Id",
                table: "Teams",
                newName: "TeamId");

            migrationBuilder.RenameIndex(
                name: "IX_Teams_Name",
                table: "Teams",
                newName: "IX_Teams_TeamName");

            migrationBuilder.RenameColumn(
                name: "Id",
                table: "TeamMembers",
                newName: "TeamMemberId");

            migrationBuilder.CreateTable(
                name: "IncidentAssignments",
                columns: table => new
                {
                    AssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IncidentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedToUserId = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    AssignedByUserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    TeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AssignedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsCurrent = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentAssignments", x => x.AssignmentId);
                    table.ForeignKey(
                        name: "FK_IncidentAssignments_AspNetUsers_AssignedByUserId",
                        column: x => x.AssignedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IncidentAssignments_AspNetUsers_AssignedToUserId",
                        column: x => x.AssignedToUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IncidentAssignments_Incidents_IncidentId",
                        column: x => x.IncidentId,
                        principalTable: "Incidents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IncidentAssignments_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "TeamId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "JobCategories",
                columns: table => new
                {
                    JobCategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobCategories", x => x.JobCategoryId);
                });

            migrationBuilder.InsertData(
                table: "JobCategories",
                columns: new[] { "JobCategoryId", "CategoryName", "Description", "IsActive" },
                values: new object[,]
                {
                    { new Guid("30000000-0000-0000-0000-000000000001"), "Application Support", "Application support and development", true },
                    { new Guid("30000000-0000-0000-0000-000000000002"), "Database Administration", "Database administration and operations", true },
                    { new Guid("30000000-0000-0000-0000-000000000003"), "Network Support", "Network engineering and support", true },
                    { new Guid("30000000-0000-0000-0000-000000000004"), "Infrastructure Management", "Infrastructure and platform management", true },
                    { new Guid("30000000-0000-0000-0000-000000000005"), "Security Operations", "Security operations and response", true }
                });

            migrationBuilder.Sql("""
                DECLARE @seededTeams TABLE
                (
                    [TeamId] uniqueidentifier NOT NULL,
                    [TeamName] nvarchar(450) NOT NULL,
                    [Description] nvarchar(max) NULL
                );
                INSERT INTO @seededTeams VALUES
                    ('20000000-0000-0000-0000-000000000001', N'Application Support', N'Application and software support'),
                    ('20000000-0000-0000-0000-000000000002', N'Database Support', N'Database operations and support'),
                    ('20000000-0000-0000-0000-000000000003', N'Network Support', N'Network operations and support'),
                    ('20000000-0000-0000-0000-000000000004', N'Infrastructure Support', N'Infrastructure and platform support'),
                    ('20000000-0000-0000-0000-000000000005', N'Security Support', N'Security operations and support');

                INSERT INTO [Teams] ([TeamId], [TeamName], [Description], [IsActive], [CreatedAtUtc], [UpdatedAtUtc])
                SELECT source.[TeamId], source.[TeamName], source.[Description], 1, SYSUTCDATETIME(), SYSUTCDATETIME()
                FROM @seededTeams AS source
                WHERE NOT EXISTS (SELECT 1 FROM [Teams] AS existing WHERE existing.[TeamName] = source.[TeamName]);
                """);

            // Backfill current assignment state for incidents created before assignment history existed.
            migrationBuilder.Sql("""
                INSERT INTO [IncidentAssignments]
                    ([AssignmentId], [IncidentId], [AssignedToUserId], [AssignedByUserId], [TeamId], [AssignedAtUtc], [IsCurrent])
                SELECT NEWID(), incident.[Id], incident.[AssignedToUserId], incident.[CreatedByUserId],
                       incident.[TeamId], incident.[UpdatedAtUtc], 1
                FROM [Incidents] AS incident
                WHERE incident.[AssignedToUserId] IS NOT NULL OR incident.[TeamId] IS NOT NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_IncidentAssignments_AssignedByUserId",
                table: "IncidentAssignments",
                column: "AssignedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_IncidentAssignments_AssignedToUserId",
                table: "IncidentAssignments",
                column: "AssignedToUserId");

            migrationBuilder.CreateIndex(
                name: "IX_IncidentAssignments_IncidentId",
                table: "IncidentAssignments",
                column: "IncidentId",
                unique: true,
                filter: "[IsCurrent] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_IncidentAssignments_TeamId",
                table: "IncidentAssignments",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_JobCategories_CategoryName",
                table: "JobCategories",
                column: "CategoryName",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IncidentAssignments");

            migrationBuilder.DropTable(
                name: "JobCategories");

            migrationBuilder.RenameColumn(
                name: "TeamName",
                table: "Teams",
                newName: "Name");

            migrationBuilder.RenameColumn(
                name: "TeamId",
                table: "Teams",
                newName: "Id");

            migrationBuilder.RenameIndex(
                name: "IX_Teams_TeamName",
                table: "Teams",
                newName: "IX_Teams_Name");

            migrationBuilder.RenameColumn(
                name: "TeamMemberId",
                table: "TeamMembers",
                newName: "Id");
        }
    }
}
