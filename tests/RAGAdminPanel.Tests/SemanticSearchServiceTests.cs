using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using RAGAdminPanel.Data;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using System;
using System.Threading.Tasks;
using Xunit;
using System.Collections.Generic;
using System.Threading;
using System.Collections.ObjectModel;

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
        var vectorStore = new Mock<IVectorStoreService>();
        var embeddingService = new Mock<IEmbeddingService>();
        var logger = new Mock<ILogger<SemanticSearchService>>();

        var service = new SemanticSearchService(
            vectorStore.Object,
            embeddingService.Object,
            factory,
            logger.Object,
            Mock.Of<ILLMService>()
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
        var vectorStore = new Mock<IVectorStoreService>();
        var embeddingService = new Mock<IEmbeddingService>();
        embeddingService
            .Setup(e => e.GenerateEmbeddingAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReadOnlyMemory<float>(new float[1536]));
        embeddingService
            .Setup(e => e.GetProviderInfo())
            .Returns(new EmbeddingProviderInfo(
                Name: "Test",
                ModelName: "test",
                Dimensions: 1536,
                IsLocal: true,
                Description: "mock"));
        vectorStore
            .Setup(v => v.SearchSimilarAsync(It.IsAny<float[]>(), It.IsAny<double>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SimilaritySearchResult>());
        var logger = new Mock<ILogger<SemanticSearchService>>();

        var service = new SemanticSearchService(
            vectorStore.Object,
            embeddingService.Object,
            factory,
            logger.Object,
            Mock.Of<ILLMService>()
        );

        var result = await service.SearchAsync("test");
        Assert.NotNull(result);
        Assert.Equal("test", result.Query);
    }
}


