using Microsoft.AspNetCore.SignalR;

namespace RAGAdminPanel.Services;

public class SettingsHub : Hub
{
    private readonly ITenantProvider _tenantProvider;

    public SettingsHub(ITenantProvider tenantProvider)
    {
        _tenantProvider = tenantProvider;
    }

    public async Task JoinTenant(Guid tenantId)
    {
        _tenantProvider.TenantId = tenantId;
        await Groups.AddToGroupAsync(Context.ConnectionId, $"ten:{tenantId}");
    }
}



