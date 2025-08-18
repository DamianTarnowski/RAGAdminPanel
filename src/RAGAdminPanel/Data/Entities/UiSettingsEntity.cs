using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace RAGAdminPanel.Data.Entities;

public class UiSettingsEntity
{
    [Column("tenant_id")]
    public Guid TenantId { get; set; } = RAGAdminPanel.Services.TenantProvider.DefaultTenant;

    [Key]
    public Guid Id { get; set; }

    [Required]
    [MaxLength(100)]
    public string Profile { get; set; } = "default";

    /// <summary>
    /// Zserializowane ustawienia UI (JSON). Przechowywane jako jsonb.
    /// </summary>
    [Column(TypeName = "jsonb")]
    public string Data { get; set; } = "{}";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}


