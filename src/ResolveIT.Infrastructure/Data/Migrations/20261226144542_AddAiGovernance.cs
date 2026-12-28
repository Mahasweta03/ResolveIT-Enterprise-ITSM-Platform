using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveIT.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAiGovernance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CorrelationId",
                table: "AuditLogs",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Outcome",
                table: "AuditLogs",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AIFeedback",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ResponseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResponseType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    FeedbackType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Comments = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AIFeedback", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AIFeedback_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AIRequestMetrics",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Operation = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Failure = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    DurationMs = table.Column<int>(type: "int", nullable: false),
                    EmbeddingMs = table.Column<int>(type: "int", nullable: true),
                    EmbeddingTokens = table.Column<int>(type: "int", nullable: true),
                    VectorSearchMs = table.Column<int>(type: "int", nullable: true),
                    LanguageModelMs = table.Column<int>(type: "int", nullable: true),
                    LanguageModelCalls = table.Column<int>(type: "int", nullable: true),
                    InputTokens = table.Column<int>(type: "int", nullable: true),
                    OutputTokens = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AIRequestMetrics", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_CorrelationId",
                table: "AuditLogs",
                column: "CorrelationId");

            migrationBuilder.CreateIndex(
                name: "IX_AIFeedback_CreatedAtUtc",
                table: "AIFeedback",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AIFeedback_ResponseId_UserId",
                table: "AIFeedback",
                columns: new[] { "ResponseId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AIFeedback_UserId",
                table: "AIFeedback",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AIRequestMetrics_CreatedAtUtc_Operation",
                table: "AIRequestMetrics",
                columns: new[] { "CreatedAtUtc", "Operation" });

            // Keep the feedback from the earlier columns and table.
            migrationBuilder.Sql("""
                INSERT INTO AIFeedback (Id, UserId, ResponseId, ResponseType, FeedbackType, Comments, CreatedAtUtc)
                SELECT NEWID(), c.UserId, m.Id, 'Answer', CASE WHEN m.IsHelpful = 1 THEN 'Helpful' ELSE 'Unhelpful' END, m.FeedbackComment, m.CreatedAtUtc
                FROM AIConversationMessages m JOIN AIConversations c ON c.Id = m.ConversationId WHERE m.IsHelpful IS NOT NULL;
                INSERT INTO AIFeedback (Id, UserId, ResponseId, ResponseType, FeedbackType, Comments, CreatedAtUtc)
                SELECT Id, UserId, InvestigationId, 'Investigation', CASE WHEN IsHelpful = 1 THEN 'Helpful' ELSE 'Unhelpful' END, Comment, UpdatedAtUtc
                FROM AIInvestigationFeedback;
                """);

            migrationBuilder.DropTable(
                name: "AIInvestigationFeedback");

            migrationBuilder.DropColumn(
                name: "FeedbackComment",
                table: "AIConversationMessages");

            migrationBuilder.DropColumn(
                name: "IsHelpful",
                table: "AIConversationMessages");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AIRequestMetrics");

            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_CorrelationId",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "CorrelationId",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "Outcome",
                table: "AuditLogs");

            migrationBuilder.AddColumn<string>(
                name: "FeedbackComment",
                table: "AIConversationMessages",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsHelpful",
                table: "AIConversationMessages",
                type: "bit",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AIInvestigationFeedback",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    InvestigationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsHelpful = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AIInvestigationFeedback", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AIInvestigationFeedback_AIInvestigations_InvestigationId",
                        column: x => x.InvestigationId,
                        principalTable: "AIInvestigations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AIInvestigationFeedback_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AIInvestigationFeedback_InvestigationId_UserId",
                table: "AIInvestigationFeedback",
                columns: new[] { "InvestigationId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AIInvestigationFeedback_UserId",
                table: "AIInvestigationFeedback",
                column: "UserId");

            // The detailed reasons become "not helpful".
            migrationBuilder.Sql("""
                UPDATE m SET IsHelpful = CASE WHEN f.FeedbackType = 'Helpful' THEN 1 ELSE 0 END, FeedbackComment = f.Comments
                FROM AIConversationMessages m JOIN AIFeedback f ON f.ResponseId = m.Id WHERE f.ResponseType = 'Answer';
                INSERT INTO AIInvestigationFeedback (Id, UserId, Comment, InvestigationId, IsHelpful, UpdatedAtUtc)
                SELECT f.Id, f.UserId, f.Comments, f.ResponseId, CASE WHEN f.FeedbackType = 'Helpful' THEN 1 ELSE 0 END, f.CreatedAtUtc
                FROM AIFeedback f JOIN AIInvestigations i ON i.Id = f.ResponseId WHERE f.ResponseType = 'Investigation';
                """);

            migrationBuilder.DropTable(
                name: "AIFeedback");
        }
    }
}
