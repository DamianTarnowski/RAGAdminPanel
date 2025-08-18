using System.ComponentModel.DataAnnotations.Schema;

namespace RAGAdminPanel.Data.Entities;

[Table("bot_documents")]
public class BotDocumentEntity
{
    [Column("tenant_id")]
    public Guid TenantId { get; set; }

    [Column("bot_id")]
    public Guid BotId { get; set; }

    [Column("document_id")]
    public Guid DocumentId { get; set; }

    public BotEntity? Bot { get; set; }
    public DocumentEntity? Document { get; set; }
}


