namespace RAGAdminPanel.Services;

public interface ITenantProvider
{
    Guid TenantId { get; set; }
    event Action? Changed;
}

public class TenantProvider : ITenantProvider
{
    public static readonly Guid DefaultTenant = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public event Action? Changed;

    public Guid TenantId
    {
        get;
        set
        {
            if (value == field) return;
            field = value;
            Changed?.Invoke();
        }
    } = DefaultTenant;
}
