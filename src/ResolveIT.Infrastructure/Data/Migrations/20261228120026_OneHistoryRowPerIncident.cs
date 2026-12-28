using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveIT.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class OneHistoryRowPerIncident : Migration
    {
        // The oldest row of each incident stays. It gets every change in Steps, the latest change, and the status of the incident.
        // Resolving wrote two rows with the same time. The change of status counts as the later one.
        private const string MergeRows = """
            UPDATE kept SET
                Status = CASE incident.Status WHEN 0 THEN 'New' WHEN 1 THEN 'Assigned' WHEN 2 THEN 'InProgress' WHEN 3 THEN 'Pending'
                    WHEN 4 THEN 'Resolved' WHEN 5 THEN 'Closed' WHEN 6 THEN 'Reopened' END,
                Steps = (SELECT step.Id AS StepId, step.ActorUserId, step.Action, step.Details, step.OldValue, step.NewValue, step.CreatedAtUtc
                    FROM IncidentHistory step WHERE step.IncidentId = kept.IncidentId
                    ORDER BY step.CreatedAtUtc, CASE step.Action WHEN 'Created' THEN 0 WHEN 'Status changed' THEN 2 ELSE 1 END, step.Id
                    FOR JSON PATH, INCLUDE_NULL_VALUES),
                ActorUserId = latest.ActorUserId, Action = latest.Action, Details = latest.Details,
                OldValue = latest.OldValue, NewValue = latest.NewValue, UpdatedAtUtc = latest.CreatedAtUtc
            FROM IncidentHistory kept
            JOIN Incidents incident ON incident.Id = kept.IncidentId
            CROSS APPLY (SELECT TOP 1 * FROM IncidentHistory item WHERE item.IncidentId = kept.IncidentId
                ORDER BY item.CreatedAtUtc DESC, CASE item.Action WHEN 'Created' THEN 0 WHEN 'Status changed' THEN 2 ELSE 1 END DESC, item.Id DESC) latest
            WHERE kept.Id = (SELECT TOP 1 item.Id FROM IncidentHistory item WHERE item.IncidentId = kept.IncidentId
                ORDER BY item.CreatedAtUtc, CASE item.Action WHEN 'Created' THEN 0 WHEN 'Status changed' THEN 2 ELSE 1 END, item.Id);

            DELETE FROM IncidentHistory WHERE Steps IS NULL;
            """;

        private const string SplitRows = """
            SELECT history.IncidentId, step.* INTO #steps FROM IncidentHistory history
            CROSS APPLY OPENJSON(history.Steps) WITH (StepId uniqueidentifier, ActorUserId nvarchar(450), Action nvarchar(120),
                Details nvarchar(max), OldValue nvarchar(max), NewValue nvarchar(max), CreatedAtUtc datetime2) step;
            DELETE FROM IncidentHistory;
            INSERT INTO IncidentHistory (Id, IncidentId, ActorUserId, Action, Details, OldValue, NewValue, CreatedAtUtc, UpdatedAtUtc, Status)
            SELECT StepId, IncidentId, ActorUserId, Action, Details, OldValue, NewValue, CreatedAtUtc, CreatedAtUtc, '' FROM #steps;
            DROP TABLE #steps;
            """;

        // In a generated script, SQL Server would otherwise reject the columns that do not exist yet.
        private static string Batch(string sql) => $"EXEC(N'{sql.Replace("'", "''")}');";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IncidentHistory_IncidentId_CreatedAtUtc",
                table: "IncidentHistory");

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "IncidentHistory",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Steps",
                table: "IncidentHistory",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.Sql(Batch(MergeRows));

            migrationBuilder.CreateIndex(
                name: "IX_IncidentHistory_IncidentId",
                table: "IncidentHistory",
                column: "IncidentId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IncidentHistory_IncidentId",
                table: "IncidentHistory");

            migrationBuilder.Sql(Batch(SplitRows));

            migrationBuilder.DropColumn(
                name: "Status",
                table: "IncidentHistory");

            migrationBuilder.DropColumn(
                name: "Steps",
                table: "IncidentHistory");

            migrationBuilder.CreateIndex(
                name: "IX_IncidentHistory_IncidentId_CreatedAtUtc",
                table: "IncidentHistory",
                columns: new[] { "IncidentId", "CreatedAtUtc" });
        }
    }
}
