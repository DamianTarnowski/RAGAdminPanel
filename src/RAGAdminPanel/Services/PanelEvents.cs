namespace RAGAdminPanel.Services;

public sealed record SettingsSaved;
public union PanelUpdate(SettingsSaved, ApiKeyNotification);

/// <summary>Deliver updates to local server-side views without a loopback HubConnection.</summary>
public sealed class PanelEvents(ILogger<PanelEvents> logger)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, HashSet<Subscription>> _tenants = [];

    public IDisposable Listen(Guid tenant, Func<PanelUpdate, Task> receive)
    {
        var entry = new Subscription(this, tenant, receive);
        lock (_gate)
        {
            if (!_tenants.TryGetValue(tenant, out var set))
                _tenants[tenant] = set = [];
            set.Add(entry);
        }
        return entry;
    }

    private void Remove(Guid tenant, Subscription entry)
    {
        lock (_gate)
        {
            if (!_tenants.TryGetValue(tenant, out var set)) return;
            set.Remove(entry);
            if (set.Count == 0) _tenants.Remove(tenant);
        }
    }

    public async Task PublishAsync(Guid tenant, PanelUpdate update)
    {
        Subscription[] targets;
        lock (_gate)
        {
            if (!_tenants.TryGetValue(tenant, out var set)) return;
            targets = [.. set];
        }
        foreach (var target in targets)
        {
            try { await target.SendAsync(update); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.LogWarning("Pominięto niedostępny widok panelu ({Kind}).", ex.GetType().Name);
            }
        }
    }

    private sealed class Subscription(PanelEvents owner, Guid tenant, Func<PanelUpdate, Task> receive) : IDisposable
    {
        private int _closed;
        public Task SendAsync(PanelUpdate update) =>
            Volatile.Read(ref _closed) == 0 ? receive(update) : Task.CompletedTask;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0) owner.Remove(tenant, this);
        }
    }
}
