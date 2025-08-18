using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Pgvector;

namespace RAGAdminPanel.Data.Entities;

/// <summary>
/// Entity dla tabeli document_embeddings w PostgreSQL z pgvector
/// </summary>
[Table("document_embeddings")]
public class DocumentEmbeddingEntity
{
    [Column("tenant_id")]
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");

    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [Column("document_id")]
    public Guid DocumentId { get; set; }

    [Required]
    [Column("chunk_index")]
    public int ChunkIndex { get; set; }

    [Required]
    [Column("content")]
    public string Content { get; set; } = "";

    [Column("embedding")]
    public Vector? Embedding { get; set; }

    /// <summary>
    /// Faktyczny wymiar embeddingu przed pad/trim (np. 384/768/1536)
    /// </summary>
    [Required]
    [Column("embedding_dimension")]
    public int EmbeddingDimension { get; set; } = 1536;

    [Required]
    [Column("embedding_model")]
    [MaxLength(100)]
    public string EmbeddingModel { get; set; } = "all-MiniLM-L6-v2";

    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Dokument do którego należy ten embedding
    /// </summary>
    [ForeignKey("DocumentId")]
    public virtual DocumentEntity? Document { get; set; }
    
    /// <summary>
    /// Pozycja rozpoczęcia chunka w oryginalnym tekście
    /// </summary>
    [NotMapped]
    public int StartPosition { get; set; }
    
    /// <summary>
    /// Pozycja zakończenia chunka w oryginalnym tekście  
    /// </summary>
    [NotMapped]
    public int EndPosition { get; set; }
    
    /// <summary>
    /// Dodatkowe metadane chunka (nie przechowywane w bazie)
    /// </summary>
    [NotMapped]
    public Dictionary<string, object> ChunkMetadata { get; set; } = new();
}
