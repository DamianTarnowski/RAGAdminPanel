using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAGAdminPanel.Migrations;

/// <inheritdoc />
public partial class _20261225203339_StoreSourceRanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "source_end",
            table: "document_embeddings",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "source_start",
            table: "document_embeddings",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "EvaluationRuns",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                BotId = table.Column<Guid>(type: "uuid", nullable: true),
                Profile = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                DatasetSize = table.Column<int>(type: "integer", nullable: false),
                StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                MetricsJson = table.Column<string>(type: "jsonb", nullable: false),
                RagConfigJson = table.Column<string>(type: "jsonb", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EvaluationRuns", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EvaluationRuns");

        migrationBuilder.DropColumn(
            name: "source_end",
            table: "document_embeddings");

        migrationBuilder.DropColumn(
            name: "source_start",
            table: "document_embeddings");
    }
}
