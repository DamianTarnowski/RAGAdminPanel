using Microsoft.Extensions.Options;
using Neo4j.Driver;
using RAGAdminPanel.Configuration;

namespace RAGAdminPanel.Services;

// A shared driver owns the connection pool. Each scoped graph service
// resolves its own organization at the start of an operation.
public sealed class GraphConnection : IAsyncDisposable, IDisposable
{
    internal IDriver? Driver { get; }
    internal bool EnableAdminConsole { get; }
    private readonly SemaphoreSlim[] _imports =
        [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1))];

    public GraphConnection(IOptions<RAGConfiguration> options)
    {
        var settings = options.Value.GraphDatabase;
        if (!settings.IsConfigured) return;
        EnableAdminConsole = settings.EnableAdminConsole;
        Driver = GraphDatabase.Driver(settings.ConnectionString,
            AuthTokens.Basic(settings.Username, settings.Password));
    }

    internal SemaphoreSlim ImportGate(Guid organization, Guid document) =>
        _imports[(uint)HashCode.Combine(organization, document) % _imports.Length];

    public async ValueTask DisposeAsync()
    {
        if (Driver is not null) await Driver.DisposeAsync();
        foreach (var gate in _imports) gate.Dispose();
    }

    public void Dispose()
    {
        Driver?.Dispose();
        foreach (var gate in _imports) gate.Dispose();
    }
}
