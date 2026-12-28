using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResolveIT.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddKnowledgeIndexing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EmbeddingModel",
                table: "KnowledgeDocuments",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IndexedApprovalStatus",
                table: "KnowledgeDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "IndexedAtUtc",
                table: "KnowledgeDocuments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IndexingAttempts",
                table: "KnowledgeDocuments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "IndexingError",
                table: "KnowledgeDocuments",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IndexingStatus",
                table: "KnowledgeDocuments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentChunks_VectorId",
                table: "DocumentChunks",
                column: "VectorId",
                unique: true,
                filter: "[VectorId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DocumentChunks_VectorId",
                table: "DocumentChunks");

            migrationBuilder.DropColumn(
                name: "EmbeddingModel",
                table: "KnowledgeDocuments");

            migrationBuilder.DropColumn(
                name: "IndexedApprovalStatus",
                table: "KnowledgeDocuments");

            migrationBuilder.DropColumn(
                name: "IndexedAtUtc",
                table: "KnowledgeDocuments");

            migrationBuilder.DropColumn(
                name: "IndexingAttempts",
                table: "KnowledgeDocuments");

            migrationBuilder.DropColumn(
                name: "IndexingError",
                table: "KnowledgeDocuments");

            migrationBuilder.DropColumn(
                name: "IndexingStatus",
                table: "KnowledgeDocuments");
        }
    }
}
