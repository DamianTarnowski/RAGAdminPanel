using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Moq;
using RAGAdminPanel.Data;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public class SemanticSearchServiceBotScopeTests
{
    [Fact]
    public async Task SearchByEmbeddingAsync_Uses_BotScoped_VectorStore_With_EfOverride()
    {
        // Arrange
        var dbOptions = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new RAGDbContext(dbOptions);
        var factory = new TestDbFactory(dbOptions);

        var vector = new Mock<IVectorStoreService>();

        // Setup both overloads; verify that bot-scoped overload with ef override is called
        vector
            .Setup(v => v.SearchSimilarForBotAsync(
                It.IsAny<Guid>(), It.IsAny<float[]>(), It.IsAny<double>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SimilaritySearchResult>
            {
                new() { Id = Guid.NewGuid(), DocumentId = Guid.NewGuid(), ChunkIndex = 0, Content = "ctx", DocumentTitle = "Doc", SimilarityScore = 0.9, EmbeddingModel = "m", DocumentType = "pdf", CreatedAt = DateTime.UtcNow }
            });

        var embedding = Mock.Of<IEmbeddingService>();
        var logger = Mock.Of<Microsoft.Extensions.Logging.ILogger<SemanticSearchService>>();
        var llm = Mock.Of<ILLMService>();

        var service = new SemanticSearchService(
            vectorStore: vector.Object,
            embeddingService: embedding,
            dbContextFactory: factory,
            logger: logger,
            llmService: llm);

        var options = new SearchOptions
        {
            BotId = Guid.NewGuid(),
            SimilarityThreshold = 0.7,
            MaxResults = 10,
            EmbeddingModel = null,
            IncludeContext = false
        };
        options.MetadataFilters["ef_search_override"] = 321;

        // Act
        var result = await service.SearchByEmbeddingAsync(new float[] { 0.1f, 0.2f, 0.3f }, options, CancellationToken.None);

        // Assert
        vector.Verify(v => v.SearchSimilarForBotAsync(
            options.BotId!.Value,
            It.IsAny<float[]>(),
            options.SimilarityThreshold,
            options.MaxResults,
            options.EmbeddingModel,
            321,
            It.IsAny<CancellationToken>()), Times.Once);

        // Ensure non-bot overload was NOT used
        vector.Verify(v => v.SearchSimilarAsync(
            It.IsAny<float[]>(), It.IsAny<double>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);

        Assert.True(result.Results.Count > 0);
    }
}


