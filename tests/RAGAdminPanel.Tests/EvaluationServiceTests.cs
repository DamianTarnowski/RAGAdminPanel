using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using RAGAdminPanel.Data;
using RAGAdminPanel.Data.Entities;
using RAGAdminPanel.Services;
using Xunit;
using System.Threading;

namespace RAGAdminPanel.Tests;

public class EvaluationServiceTests
{
    private class TestRAGDbContext : RAGDbContext
    {
        public TestRAGDbContext(DbContextOptions<RAGDbContext> options) : base(options) { }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            // InMemory provider nie obsługuje Pgvector.Vector – ignoruj property Embedding w testach
            modelBuilder.Entity<DocumentEmbeddingEntity>().Ignore(e => e.Embedding);
        }
    }

    private sealed class TestFactory : IDbContextFactory<RAGDbContext>
    {
        private readonly DbContextOptions<RAGDbContext> _options;
        public TestFactory(DbContextOptions<RAGDbContext> options) { _options = options; }
        public RAGDbContext CreateDbContext() => new TestRAGDbContext(_options);
        public ValueTask<RAGDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => new(new TestRAGDbContext(_options));
    }

    private static (RAGDbContext Db, IDbContextFactory<RAGDbContext> Factory) CreateDb()
    {
        var options = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new TestRAGDbContext(options);
        var factory = new TestFactory(options);
        return (db, factory);
    }

    [Fact]
    public async Task Evaluation_Starts_And_Completes_With_Metrics()
    {
        var (db, factory) = CreateDb();

        // Arrange: seed one document for default tenant
        db.Documents.Add(new DocumentEntity
        {
            Id = Guid.NewGuid(),
            TenantId = TenantProvider.DefaultTenant,
            Title = "Test Doc",
            Content = "To jest przykładowa treść dokumentu do ewaluacji.",
            FileType = "txt",
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var tenant = new TenantProvider();
        var logger = new Mock<ILogger<EvaluationService>>();
        var svc = new EvaluationService(factory, logger.Object, tenant);

        // Act
        var run = await svc.StartEvaluationAsync(datasetSize: 10, profile: "default");

        // Poczekaj chwilę na background task
        await Task.Delay(1500);

        var completed = await svc.GetEvaluationAsync(run.Id);

        // Assert
        Assert.NotNull(completed);
        Assert.Equal("Success", completed!.Status);
        Assert.False(string.IsNullOrWhiteSpace(completed.MetricsJson));
    }
}


