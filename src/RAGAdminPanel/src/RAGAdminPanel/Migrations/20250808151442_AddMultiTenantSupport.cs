using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAGAdminPanel.src.RAGAdminPanel.Migrations
{
    /// <inheritdoc />
    public partial class AddMultiTenantSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "UiSettings",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "documents",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "document_embeddings",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "ChatConversations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "idx_ui_settings_tenant",
                table: "UiSettings",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "idx_documents_tenant",
                table: "documents",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "idx_document_embeddings_tenant",
                table: "document_embeddings",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "idx_chat_conversations_tenant",
                table: "ChatConversations",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "idx_ui_settings_tenant",
                table: "UiSettings");

            migrationBuilder.DropIndex(
                name: "idx_documents_tenant",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "idx_document_embeddings_tenant",
                table: "document_embeddings");

            migrationBuilder.DropIndex(
                name: "idx_chat_conversations_tenant",
                table: "ChatConversations");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "UiSettings");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "document_embeddings");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "ChatConversations");
        }
    }
}
