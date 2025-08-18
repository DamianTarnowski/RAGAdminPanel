using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace RAGAdminPanel.Migrations
{
    /// <inheritdoc />
    public partial class Bootstrap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Vector>(
                name: "embedding",
                table: "document_embeddings",
                type: "vector(1536)",
                nullable: true,
                oldClrType: typeof(Vector),
                oldType: "vector(384)",
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "embedding_dimension",
                table: "document_embeddings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "idx_document_embeddings_dimension",
                table: "document_embeddings",
                column: "embedding_dimension");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "idx_document_embeddings_dimension",
                table: "document_embeddings");

            migrationBuilder.DropColumn(
                name: "embedding_dimension",
                table: "document_embeddings");

            migrationBuilder.AlterColumn<Vector>(
                name: "embedding",
                table: "document_embeddings",
                type: "vector(384)",
                nullable: true,
                oldClrType: typeof(Vector),
                oldType: "vector(1536)",
                oldNullable: true);
        }
    }
}
