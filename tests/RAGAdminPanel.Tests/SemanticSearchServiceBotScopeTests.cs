using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RAGAdminPanel.Data;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class SemanticSearchServiceBotScopeTests
{
    [Fact]
    public async Task SearchByEmbeddingAsync_Uses_BotScoped_VectorStore_With_EfOverride()
    {
        var dbOptions = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var vector = new Mock<IVectorStoreService>(MockBehavior.Strict);
        using var encoder = new LocalTextEncoder();
        var embedding = new LocalEmbeddingService(encoder, NullLogger<LocalEmbeddingService>.Instance);
        var input = await embedding.GenerateEmbeddingAsync("Pomiar w dolinie");
        Assert.NotNull(input);

        var options = new SearchOptions { BotId = Guid.NewGuid(), IncludeContext = false };
        options.MetadataFilters["ef_search_override"] = 321;
        var expectedBot = options.BotId;
        // Only the persistence boundary is observed here. PostgresIndexTests
        // covers the actual SQL, including the corresponding lexical filter.
        vector.Setup(v => v.SearchByOptionsAsync(It.IsAny<float[]>(),
                It.Is<SearchOptions>(o => o.BotId == expectedBot), 321, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var service = new SemanticSearchService(vector.Object, embedding,
            new TestDbFactory(dbOptions), NullLogger<SemanticSearchService>.Instance, llmService: null);
        var result = await service.SearchByEmbeddingAsync(input.Value.ToArray(), options);
        Assert.Empty(result.Results);
        vector.Verify(v => v.SearchByOptionsAsync(It.Is<float[]>(values => values.Length == 384),
            It.Is<SearchOptions>(o => o.BotId == expectedBot), 321, It.IsAny<CancellationToken>()), Times.Once);
        vector.VerifyNoOtherCalls();
    }
}
