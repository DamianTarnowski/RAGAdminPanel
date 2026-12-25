using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RAGAdminPanel.Data;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using System;
using System.Threading.Tasks;
using Xunit;
using System.Collections.Generic;
using System.Threading;

namespace RAGAdminPanel.Tests;

public class SemanticSearchServiceTests
{
    private (RAGDbContext Db, TestDbFactory Factory) CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return (new RAGDbContext(options), new TestDbFactory(options));
    }

    [Fact]
    public async Task AnalyzeQueryAsync_Returns_Expected_Metadata()
    {
        // Arrange
        var (db, factory) = CreateInMemoryDb();
        await using var release = db;
        var vectorStore = new Mock<IVectorStoreService>();
        using var encoder = new LocalTextEncoder();
        var embeddingService = new LocalEmbeddingService(encoder, NullLogger<LocalEmbeddingService>.Instance);
        var logger = NullLogger<SemanticSearchService>.Instance;

        var service = new SemanticSearchService(
            vectorStore.Object,
            embeddingService,
            factory,
            logger,
            llmService: null
        );

        // Act
        var analysis = await service.AnalyzeQueryAsync("Jak skonfigurować API?", default);

        // Assert
        Assert.Equal("Jak skonfigurować API?", analysis.OriginalQuery);
        Assert.NotEmpty(analysis.Keywords);
        Assert.NotEmpty(analysis.Intents);
        Assert.InRange(analysis.ExpectedResultCount, 0, 100);
    }

    [Fact]
    public async Task SearchAsync_Returns_Result_Object()
    {
        var (db, factory) = CreateInMemoryDb();
        await using var release = db;
        var vectorStore = new Mock<IVectorStoreService>();
        using var encoder = new LocalTextEncoder();
        var embeddingService = new LocalEmbeddingService(encoder, NullLogger<LocalEmbeddingService>.Instance);
        vectorStore
            .Setup(v => v.SearchByOptionsAsync(It.Is<float[]>(values => values.Length == 384),
                It.IsAny<SearchOptions>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var logger = NullLogger<SemanticSearchService>.Instance;

        var service = new SemanticSearchService(
            vectorStore.Object,
            embeddingService,
            factory,
            logger,
            llmService: null
        );

        var result = await service.SearchAsync("test", new() { RewriteQuery = false, UseReranking = false });
        vectorStore.Verify(v => v.SearchByOptionsAsync(It.Is<float[]>(values => values.Length == 384),
            It.IsAny<SearchOptions>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.NotNull(result);
        Assert.Equal("test", result.Query);
    }
}
