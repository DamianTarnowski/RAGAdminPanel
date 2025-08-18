using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAGAdminPanel.src.RAGAdminPanel.Migrations
{
    /// <inheritdoc />
    public partial class AddBots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "uuid_generate_v4()"),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    public_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    secret_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    config = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bots", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "bot_documents",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bot_documents", x => new { x.tenant_id, x.bot_id, x.document_id });
                    table.ForeignKey(
                        name: "FK_bot_documents_bots_bot_id",
                        column: x => x.bot_id,
                        principalTable: "bots",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_bot_documents_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "idx_bot_docs_bot",
                table: "bot_documents",
                columns: new[] { "tenant_id", "bot_id" });

            migrationBuilder.CreateIndex(
                name: "idx_bot_docs_doc",
                table: "bot_documents",
                columns: new[] { "tenant_id", "document_id" });

            migrationBuilder.CreateIndex(
                name: "IX_bot_documents_bot_id",
                table: "bot_documents",
                column: "bot_id");

            migrationBuilder.CreateIndex(
                name: "IX_bot_documents_document_id",
                table: "bot_documents",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "IX_bots_public_key",
                table: "bots",
                column: "public_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_bots_tenant_id_name",
                table: "bots",
                columns: new[] { "tenant_id", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bot_documents");

            migrationBuilder.DropTable(
                name: "bots");
        }
    }
}
