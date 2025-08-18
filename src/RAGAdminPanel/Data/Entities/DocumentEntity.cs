using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace RAGAdminPanel.Data.Entities;

/// <summary>
/// Entity dla tabeli documents w PostgreSQL
/// </summary>
[Table("documents")]
public class DocumentEntity
{
    [Column("tenant_id")]
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");

    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [Column("title")]
    [MaxLength(500)]
    public string Title { get; set; } = "";

    [Required]
    [Column("content")]
    public string Content { get; set; } = "";

    [Column("source_path")]
    [MaxLength(1000)]
    public string? SourcePath { get; set; }

    [Column("file_type")]
    [MaxLength(50)]
    public string? FileType { get; set; }

    [Column("metadata", TypeName = "jsonb")]
    public string? Metadata { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("updated_at")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Embeddingi należące do tego dokumentu
    /// </summary>
    public virtual ICollection<DocumentEmbeddingEntity> Embeddings { get; set; } = new List<DocumentEmbeddingEntity>();
}
