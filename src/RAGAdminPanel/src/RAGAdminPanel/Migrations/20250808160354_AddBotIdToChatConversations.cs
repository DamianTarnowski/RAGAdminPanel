using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAGAdminPanel.src.RAGAdminPanel.Migrations
{
    /// <inheritdoc />
    public partial class AddBotIdToChatConversations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "bot_id",
                table: "ChatConversations",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "idx_chat_conversations_bot",
                table: "ChatConversations",
                column: "bot_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "idx_chat_conversations_bot",
                table: "ChatConversations");

            migrationBuilder.DropColumn(
                name: "bot_id",
                table: "ChatConversations");
        }
    }
}
