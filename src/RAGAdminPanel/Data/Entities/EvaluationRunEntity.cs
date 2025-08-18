using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace RAGAdminPanel.Data.Entities;

public class EvaluationRunEntity
{
    [Key]
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid? BotId { get; set; }

    [MaxLength(100)]
    public string Profile { get; set; } = "default";

    [MaxLength(40)]
    public string Status { get; set; } = "Pending"; // Pending/Running/Success/Failed

    public int DatasetSize { get; set; }

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }

    [Column(TypeName = "jsonb")]
    public string MetricsJson { get; set; } = "{}"; // JSON raportu (np. ragas)

    [Column(TypeName = "jsonb")]
    public string RagConfigJson { get; set; } = "{}"; // snapshot konfiguracji RAG/bota/UI

    [MaxLength(500)]
    public string? Notes { get; set; }
}


