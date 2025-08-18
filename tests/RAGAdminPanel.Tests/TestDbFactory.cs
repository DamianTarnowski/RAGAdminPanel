using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RAGAdminPanel.Data;

namespace RAGAdminPanel.Tests;

public sealed class TestDbFactory : IDbContextFactory<RAGDbContext>
{
    private readonly DbContextOptions<RAGDbContext> _options;

    public TestDbFactory(DbContextOptions<RAGDbContext> options)
    {
        _options = options;
    }

    public RAGDbContext CreateDbContext()
    {
        return new RAGDbContext(_options);
    }

    public ValueTask<RAGDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        return new ValueTask<RAGDbContext>(new RAGDbContext(_options));
    }
}


