using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveIT.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class SecureRoleAndTeamAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_Teams_TeamId",
                table: "AspNetUsers");

            migrationBuilder.DropForeignKey(
                name: "FK_ChangeApprovals_ChangeRequests_ChangeRequestId",
                table: "ChangeApprovals");

            migrationBuilder.DropForeignKey(
                name: "FK_IncidentComments_Incidents_IncidentId",
                table: "IncidentComments");

            migrationBuilder.DropForeignKey(
                name: "FK_IncidentHistory_Incidents_IncidentId",
                table: "IncidentHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_Incidents_Teams_TeamId",
                table: "Incidents");

            migrationBuilder.DropForeignKey(
                name: "FK_IncidentSlas_Incidents_IncidentId",
                table: "IncidentSlas");

            migrationBuilder.DropForeignKey(
                name: "FK_ProblemIncidentLinks_ProblemRecords_ProblemRecordId",
                table: "ProblemIncidentLinks");

            migrationBuilder.DropIndex(
                name: "IX_ProblemIncidentLinks_ProblemRecordId",
                table: "ProblemIncidentLinks");

            migrationBuilder.DropIndex(
                name: "IX_IncidentHistory_IncidentId",
                table: "IncidentHistory");

            migrationBuilder.DropIndex(
                name: "IX_ChangeApprovals_ChangeRequestId",
                table: "ChangeApprovals");

            migrationBuilder.AlterColumn<string>(
                name: "TeamLeadUserId",
                table: "Teams",
                type: "nvarchar(450)",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "Notifications",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<Guid>(
                name: "SlaPolicyId",
                table: "IncidentSlas",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AlterColumn<string>(
                name: "CreatedByUserId",
                table: "Incidents",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "ActorUserId",
                table: "IncidentHistory",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "Action",
                table: "IncidentHistory",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<string>(
                name: "NewValue",
                table: "IncidentHistory",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OldValue",
                table: "IncidentHistory",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "AuthorUserId",
                table: "IncidentComments",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "RequestedByUserId",
                table: "ChangeRequests",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "ApproverUserId",
                table: "ChangeApprovals",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAtUtc",
                table: "AspNetUsers",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "AspNetUsers",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.CreateTable(
                name: "TeamMembers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    JoinedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeamMembers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeamMembers_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql(@"
UPDATE incidentSla
SET SlaPolicyId = policy.Id
FROM IncidentSlas AS incidentSla
INNER JOIN Incidents AS incident ON incident.Id = incidentSla.IncidentId
INNER JOIN SlaPolicies AS policy ON policy.Priority = incident.Priority;

INSERT INTO TeamMembers (Id, TeamId, UserId, JoinedAtUtc, CreatedAtUtc, UpdatedAtUtc)
SELECT NEWID(), users.TeamId, users.Id, SYSUTCDATETIME(), SYSUTCDATETIME(), SYSUTCDATETIME()
FROM AspNetUsers AS users
WHERE users.TeamId IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM TeamMembers AS members WHERE members.TeamId = users.TeamId AND members.UserId = users.Id);

UPDATE AspNetUsers SET CreatedAtUtc = SYSUTCDATETIME() WHERE CreatedAtUtc = '0001-01-01T00:00:00';
UPDATE AspNetUsers SET UpdatedAtUtc = SYSUTCDATETIME() WHERE UpdatedAtUtc = '0001-01-01T00:00:00';
");

            migrationBuilder.UpdateData(
                table: "Teams",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111111"),
                column: "TeamLeadUserId",
                value: null);

            migrationBuilder.CreateIndex(
                name: "IX_Teams_TeamLeadUserId",
                table: "Teams",
                column: "TeamLeadUserId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SlaPolicies_ResolutionMinutes",
                table: "SlaPolicies",
                sql: "[ResolutionMinutes] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SlaPolicies_ResponseMinutes",
                table: "SlaPolicies",
                sql: "[ResponseMinutes] > 0");

            migrationBuilder.CreateIndex(
                name: "IX_ProblemIncidentLinks_IncidentId",
                table: "ProblemIncidentLinks",
                column: "IncidentId");

            migrationBuilder.CreateIndex(
                name: "IX_ProblemIncidentLinks_ProblemRecordId_IncidentId",
                table: "ProblemIncidentLinks",
                columns: new[] { "ProblemRecordId", "IncidentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_UserId_IsRead_CreatedAtUtc",
                table: "Notifications",
                columns: new[] { "UserId", "IsRead", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_IncidentSlas_SlaPolicyId",
                table: "IncidentSlas",
                column: "SlaPolicyId");

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_CreatedByUserId",
                table: "Incidents",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_IncidentHistory_ActorUserId",
                table: "IncidentHistory",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_IncidentHistory_IncidentId_CreatedAtUtc",
                table: "IncidentHistory",
                columns: new[] { "IncidentId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_IncidentComments_AuthorUserId",
                table: "IncidentComments",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_RequestedByUserId",
                table: "ChangeRequests",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_Status_UpdatedAtUtc",
                table: "ChangeRequests",
                columns: new[] { "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeApprovals_ApproverUserId",
                table: "ChangeApprovals",
                column: "ApproverUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeApprovals_ChangeRequestId_CreatedAtUtc",
                table: "ChangeApprovals",
                columns: new[] { "ChangeRequestId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembers_TeamId_UserId",
                table: "TeamMembers",
                columns: new[] { "TeamId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembers_UserId",
                table: "TeamMembers",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_Teams_TeamId",
                table: "AspNetUsers",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ChangeApprovals_AspNetUsers_ApproverUserId",
                table: "ChangeApprovals",
                column: "ApproverUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ChangeApprovals_ChangeRequests_ChangeRequestId",
                table: "ChangeApprovals",
                column: "ChangeRequestId",
                principalTable: "ChangeRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ChangeRequests_AspNetUsers_RequestedByUserId",
                table: "ChangeRequests",
                column: "RequestedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_IncidentComments_AspNetUsers_AuthorUserId",
                table: "IncidentComments",
                column: "AuthorUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_IncidentComments_Incidents_IncidentId",
                table: "IncidentComments",
                column: "IncidentId",
                principalTable: "Incidents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_IncidentHistory_AspNetUsers_ActorUserId",
                table: "IncidentHistory",
                column: "ActorUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_IncidentHistory_Incidents_IncidentId",
                table: "IncidentHistory",
                column: "IncidentId",
                principalTable: "Incidents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Incidents_AspNetUsers_AssignedToUserId",
                table: "Incidents",
                column: "AssignedToUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Incidents_AspNetUsers_CreatedByUserId",
                table: "Incidents",
                column: "CreatedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Incidents_Teams_TeamId",
                table: "Incidents",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_IncidentSlas_Incidents_IncidentId",
                table: "IncidentSlas",
                column: "IncidentId",
                principalTable: "Incidents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_IncidentSlas_SlaPolicies_SlaPolicyId",
                table: "IncidentSlas",
                column: "SlaPolicyId",
                principalTable: "SlaPolicies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Notifications_AspNetUsers_UserId",
                table: "Notifications",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProblemIncidentLinks_Incidents_IncidentId",
                table: "ProblemIncidentLinks",
                column: "IncidentId",
                principalTable: "Incidents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProblemIncidentLinks_ProblemRecords_ProblemRecordId",
                table: "ProblemIncidentLinks",
                column: "ProblemRecordId",
                principalTable: "ProblemRecords",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Teams_AspNetUsers_TeamLeadUserId",
                table: "Teams",
                column: "TeamLeadUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_Teams_TeamId",
                table: "AspNetUsers");

            migrationBuilder.DropForeignKey(
                name: "FK_ChangeApprovals_AspNetUsers_ApproverUserId",
                table: "ChangeApprovals");

            migrationBuilder.DropForeignKey(
                name: "FK_ChangeApprovals_ChangeRequests_ChangeRequestId",
                table: "ChangeApprovals");

            migrationBuilder.DropForeignKey(
                name: "FK_ChangeRequests_AspNetUsers_RequestedByUserId",
                table: "ChangeRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_IncidentComments_AspNetUsers_AuthorUserId",
                table: "IncidentComments");

            migrationBuilder.DropForeignKey(
                name: "FK_IncidentComments_Incidents_IncidentId",
                table: "IncidentComments");

            migrationBuilder.DropForeignKey(
                name: "FK_IncidentHistory_AspNetUsers_ActorUserId",
                table: "IncidentHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_IncidentHistory_Incidents_IncidentId",
                table: "IncidentHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_Incidents_AspNetUsers_AssignedToUserId",
                table: "Incidents");

            migrationBuilder.DropForeignKey(
                name: "FK_Incidents_AspNetUsers_CreatedByUserId",
                table: "Incidents");

            migrationBuilder.DropForeignKey(
                name: "FK_Incidents_Teams_TeamId",
                table: "Incidents");

            migrationBuilder.DropForeignKey(
                name: "FK_IncidentSlas_Incidents_IncidentId",
                table: "IncidentSlas");

            migrationBuilder.DropForeignKey(
                name: "FK_IncidentSlas_SlaPolicies_SlaPolicyId",
                table: "IncidentSlas");

            migrationBuilder.DropForeignKey(
                name: "FK_Notifications_AspNetUsers_UserId",
                table: "Notifications");

            migrationBuilder.DropForeignKey(
                name: "FK_ProblemIncidentLinks_Incidents_IncidentId",
                table: "ProblemIncidentLinks");

            migrationBuilder.DropForeignKey(
                name: "FK_ProblemIncidentLinks_ProblemRecords_ProblemRecordId",
                table: "ProblemIncidentLinks");

            migrationBuilder.DropForeignKey(
                name: "FK_Teams_AspNetUsers_TeamLeadUserId",
                table: "Teams");

            migrationBuilder.DropTable(
                name: "TeamMembers");

            migrationBuilder.DropIndex(
                name: "IX_Teams_TeamLeadUserId",
                table: "Teams");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SlaPolicies_ResolutionMinutes",
                table: "SlaPolicies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SlaPolicies_ResponseMinutes",
                table: "SlaPolicies");

            migrationBuilder.DropIndex(
                name: "IX_ProblemIncidentLinks_IncidentId",
                table: "ProblemIncidentLinks");

            migrationBuilder.DropIndex(
                name: "IX_ProblemIncidentLinks_ProblemRecordId_IncidentId",
                table: "ProblemIncidentLinks");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_UserId_IsRead_CreatedAtUtc",
                table: "Notifications");

            migrationBuilder.DropIndex(
                name: "IX_IncidentSlas_SlaPolicyId",
                table: "IncidentSlas");

            migrationBuilder.DropIndex(
                name: "IX_Incidents_CreatedByUserId",
                table: "Incidents");

            migrationBuilder.DropIndex(
                name: "IX_IncidentHistory_ActorUserId",
                table: "IncidentHistory");

            migrationBuilder.DropIndex(
                name: "IX_IncidentHistory_IncidentId_CreatedAtUtc",
                table: "IncidentHistory");

            migrationBuilder.DropIndex(
                name: "IX_IncidentComments_AuthorUserId",
                table: "IncidentComments");

            migrationBuilder.DropIndex(
                name: "IX_ChangeRequests_RequestedByUserId",
                table: "ChangeRequests");

            migrationBuilder.DropIndex(
                name: "IX_ChangeRequests_Status_UpdatedAtUtc",
                table: "ChangeRequests");

            migrationBuilder.DropIndex(
                name: "IX_ChangeApprovals_ApproverUserId",
                table: "ChangeApprovals");

            migrationBuilder.DropIndex(
                name: "IX_ChangeApprovals_ChangeRequestId_CreatedAtUtc",
                table: "ChangeApprovals");

            migrationBuilder.DropColumn(
                name: "SlaPolicyId",
                table: "IncidentSlas");

            migrationBuilder.DropColumn(
                name: "NewValue",
                table: "IncidentHistory");

            migrationBuilder.DropColumn(
                name: "OldValue",
                table: "IncidentHistory");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "AspNetUsers");

            migrationBuilder.AlterColumn<Guid>(
                name: "TeamLeadUserId",
                table: "Teams",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "Notifications",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.AlterColumn<string>(
                name: "CreatedByUserId",
                table: "Incidents",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.AlterColumn<string>(
                name: "ActorUserId",
                table: "IncidentHistory",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.AlterColumn<string>(
                name: "Action",
                table: "IncidentHistory",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<string>(
                name: "AuthorUserId",
                table: "IncidentComments",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.AlterColumn<string>(
                name: "RequestedByUserId",
                table: "ChangeRequests",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.AlterColumn<string>(
                name: "ApproverUserId",
                table: "ChangeApprovals",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.UpdateData(
                table: "Teams",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111111"),
                column: "TeamLeadUserId",
                value: null);

            migrationBuilder.CreateIndex(
                name: "IX_ProblemIncidentLinks_ProblemRecordId",
                table: "ProblemIncidentLinks",
                column: "ProblemRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_IncidentHistory_IncidentId",
                table: "IncidentHistory",
                column: "IncidentId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeApprovals_ChangeRequestId",
                table: "ChangeApprovals",
                column: "ChangeRequestId");

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_Teams_TeamId",
                table: "AspNetUsers",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ChangeApprovals_ChangeRequests_ChangeRequestId",
                table: "ChangeApprovals",
                column: "ChangeRequestId",
                principalTable: "ChangeRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_IncidentComments_Incidents_IncidentId",
                table: "IncidentComments",
                column: "IncidentId",
                principalTable: "Incidents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_IncidentHistory_Incidents_IncidentId",
                table: "IncidentHistory",
                column: "IncidentId",
                principalTable: "Incidents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Incidents_Teams_TeamId",
                table: "Incidents",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_IncidentSlas_Incidents_IncidentId",
                table: "IncidentSlas",
                column: "IncidentId",
                principalTable: "Incidents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ProblemIncidentLinks_ProblemRecords_ProblemRecordId",
                table: "ProblemIncidentLinks",
                column: "ProblemRecordId",
                principalTable: "ProblemRecords",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
