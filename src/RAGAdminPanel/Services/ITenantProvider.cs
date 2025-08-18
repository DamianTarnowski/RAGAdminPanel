namespace RAGAdminPanel.Services;

public interface ITenantProvider
{
    Guid TenantId { get; set; }
}

public class TenantProvider : ITenantProvider
{
    // Domyślny tenant (single-tenant fallback)
    public static readonly Guid DefaultTenant = Guid.Parse("00000000-0000-0000-0000-000000000001");

    public Guid TenantId { get; set; } = DefaultTenant;
}


