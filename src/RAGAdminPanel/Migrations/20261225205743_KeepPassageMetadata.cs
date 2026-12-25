using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAGAdminPanel.Migrations;

/// <inheritdoc />
public partial class _20261225205743_KeepPassageMetadata : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "chunk_metadata",
            table: "document_embeddings",
            type: "jsonb",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "chunk_metadata",
            table: "document_embeddings");
    }
}
