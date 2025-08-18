using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace RAGAdminPanel.Data.Entities;

[Table("bots")]
public class BotEntity
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; }

    [Column("tenant_id")]
    public Guid TenantId { get; set; }

    [Required]
    [MaxLength(200)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Column("is_enabled")]
    public bool IsEnabled { get; set; } = true;

    [MaxLength(64)]
    [Column("public_key")]
    public string PublicKey { get; set; } = string.Empty;

    [MaxLength(64)]
    [Column("secret_key")]
    public string SecretKey { get; set; } = string.Empty;

    [Column("config", TypeName = "jsonb")]
    public string ConfigJson { get; set; } = "{}";

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<BotDocumentEntity> Documents { get; set; } = new List<BotDocumentEntity>();
}


