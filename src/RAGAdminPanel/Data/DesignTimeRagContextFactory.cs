using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RAGAdminPanel.Data;

/// <summary>Design-time commands must not start the web host, run its seed or configure any model.</summary>
public sealed class DesignTimeRagContextFactory : IDesignTimeDbContextFactory<RAGDbContext>
{
    public RAGDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("RAG_DESIGN_CONNECTION");
        var options = new DbContextOptionsBuilder<RAGDbContext>()
            .UseNpgsql(connection, database => database.UseVector())
            .Options;
        return new RAGDbContext(options);
    }
}
