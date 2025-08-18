using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace RAGAdminPanel.Data.Entities;

public class ChatConversationEntity
{
    [Column("tenant_id")]
    public Guid TenantId { get; set; } = RAGAdminPanel.Services.TenantProvider.DefaultTenant;

    [Key]
    public Guid Id { get; set; }

    [Column("bot_id")]
    public Guid? BotId { get; set; }

    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = "Nowa konwersacja";

    /// <summary>
    /// Zserializowane wiadomości (lista ConversationMessage) jako JSONB
    /// </summary>
    [Column(TypeName = "jsonb")]
    public string MessagesJson { get; set; } = "[]";

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}


