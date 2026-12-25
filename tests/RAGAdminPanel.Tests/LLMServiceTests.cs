using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Moq;
using RAGAdminPanel.Services;
using RAGAdminPanel.Models;
using Xunit;
using System.Collections.Generic;
using Microsoft.SemanticKernel;
using System.Linq;
using Microsoft.EntityFrameworkCore;

namespace RAGAdminPanel.Tests;

public class LLMServiceTests
{
    // TODO: run this scenario against an explicitly configured provider instead of the legacy test double.
    [Trait("Category", "LegacyProvider")]
    [Fact(Skip = "Ten scenariusz wymaga zastąpienia symulacji odpowiedzi testem z rzeczywistym dostawcą.")]
    public async Task CheckModelHealthAsync_Returns_Unavailable_When_Kernel_Null()
    {
        var logger = new Mock<ILogger<LLMService>>();
        var kernel = Kernel.CreateBuilder().Build();
        var cfg = new Mock<IConfigurationManager>();
        cfg.Setup(m => m.GetValidatedProviderConfigAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ProviderConfiguration { ProviderName = "OpenAI", ApiKey = "k", BaseUrl = "https://api.openai.com/v1", ChatModel = "gpt-4o" });
        var notif = new Mock<IApiKeyNotificationService>();
        notif.Setup(n => n.ValidateProviderAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(new ApiKeyValidationResult { ProviderName = "llm", IsValid = true });
        var service = new LLMService(kernel, logger.Object, cfg.Object, notif.Object);

        var health = await service.CheckModelHealthAsync();

        Assert.False(health.IsAvailable);
        Assert.True(health.Issues.Count >= 0);
    }

    // TODO: run this scenario against an explicitly configured provider instead of the legacy test double.
    [Trait("Category", "LegacyProvider")]
    [Fact(Skip = "Ten scenariusz wymaga zastąpienia symulacji odpowiedzi testem z rzeczywistym dostawcą.")]
    public async Task RAGService_QueryAsync_Throws_Timeout_On_Slow_Search()
    {
        // Arrange slow semantic search
        var semantic = new Moq.Mock<ISemanticSearchService>();
        semantic.Setup(s => s.SearchAsync(It.IsAny<string>(), It.IsAny<SearchOptions?>(), It.IsAny<CancellationToken>()))
            .Returns(async (string q, SearchOptions? o, CancellationToken ct) =>
            {
                await Task.Delay(2000, ct);
                return new SemanticSearchResult();
            });

        var logger = new Mock<ILogger<RAGService>>();
        var graph = new Mock<IGraphDatabaseService>();
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<RAGAdminPanel.Data.RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var dbFactory = new RAGAdminPanel.Tests.TestDbFactory(options);
        var service = new RAGService(
            Mock.Of<IDocumentProcessorService>(),
            Mock.Of<IVectorStoreService>(),
            semantic.Object,
            Mock.Of<ILLMService>(),
            Mock.Of<IEmbeddingService>(),
            graph.Object,
            logger.Object,
            dbFactory
        );

        var opts = new RAGOptions { TimeoutSeconds = 1, UseHybridSearch = false };

        // Act + Assert
        await Assert.ThrowsAsync<TimeoutException>(() => service.QueryAsync("pytanie", opts));
    }

    // TODO: run this scenario against an explicitly configured provider instead of the legacy test double.
    [Trait("Category", "LegacyProvider")]
    [Fact(Skip = "Ten scenariusz wymaga zastąpienia symulacji odpowiedzi testem z rzeczywistym dostawcą.")]
    public async Task GenerateConversationalResponseStreamAsync_Fallback_Streams_Text_On_Kernel_Null()
    {
        var logger = new Mock<ILogger<LLMService>>();
        // Kernel bez skonfigurowanego providera chat → brak IChatCompletionService → fallback
        var kernel = Kernel.CreateBuilder().Build();
        var cfg = new Mock<IConfigurationManager>();
        cfg.Setup(m => m.GetValidatedProviderConfigAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ProviderConfiguration { ProviderName = "OpenAI", ApiKey = "k", BaseUrl = "https://api.openai.com/v1", ChatModel = "gpt-4o" });
        var notif = new Mock<IApiKeyNotificationService>();
        notif.Setup(n => n.ValidateProviderAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(new ApiKeyValidationResult { ProviderName = "llm", IsValid = true });
        var service = new LLMService(kernel, logger.Object, cfg.Object, notif.Object);
        var results = new List<SearchResultItem>
        {
            new() { Id = Guid.NewGuid(), DocumentId = Guid.NewGuid(), DocumentTitle = "Doc", Content = "abc", SimilarityScore = 0.9 }
        };
        var history = new List<ConversationMessage> { new() { Role = MessageRole.User, Content = "hi" } };

        var chunks = new List<string>();
        await foreach (var c in service.GenerateConversationalResponseStreamAsync("hi", results, history))
        {
            chunks.Add(c);
        }

        Assert.True(chunks.Count > 0);
    }

    // TODO: run this scenario against an explicitly configured provider instead of the legacy test double.
    [Trait("Category", "LegacyProvider")]
    [Fact(Skip = "Ten scenariusz wymaga zastąpienia symulacji odpowiedzi testem z rzeczywistym dostawcą.")]
    public async Task GenerateResponseAsync_Throws_When_Kernel_Not_Configured()
    {
        var logger = new Mock<ILogger<LLMService>>();
        var kernel = Kernel.CreateBuilder().Build();
        var cfg = new Mock<IConfigurationManager>();
        cfg.Setup(m => m.GetValidatedProviderConfigAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new ProviderConfiguration { ProviderName = "OpenAI", ApiKey = "k", BaseUrl = "https://api.openai.com/v1", ChatModel = "gpt-4o" });
        var notif = new Mock<IApiKeyNotificationService>();
        notif.Setup(n => n.ValidateProviderAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(new ApiKeyValidationResult { ProviderName = "llm", IsValid = true });
        var service = new LLMService(kernel, logger.Object, cfg.Object, notif.Object);
        var results = new List<SearchResultItem>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GenerateResponseAsync("q", results));
    }
}
