using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using System.Net.Http;
using Moq;
using RAGAdminPanel.Data;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public class RAGPipelineIntegrationTests
{
    private sealed class LiveFactAttribute : FactAttribute
    {
        public LiveFactAttribute(string provider)
        {
            if (Environment.GetEnvironmentVariable("RUN_LIVE_TESTS") != "1" ||
                !string.Equals(Environment.GetEnvironmentVariable("RAG_TEST_PROVIDER"), provider,
                    StringComparison.OrdinalIgnoreCase))
                Skip = $"Set RUN_LIVE_TESTS=1 and RAG_TEST_PROVIDER={provider} to use a real provider.";
        }
    }

    private static IConfiguration Settings()
    {
        var path = Environment.GetEnvironmentVariable("RAG_TEST_SETTINGS")
            ?? Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json");
        return new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(path), optional: true)
            .AddUserSecrets<RAGAdminPanel.Services.RAGService>(optional: true)
            .AddEnvironmentVariables().Build();
    }

    private static string Model(string provider)
    {
        var model = Settings()[$"RAG:{provider}:ChatModel"];
        return !string.IsNullOrWhiteSpace(model) ? model :
            throw new InvalidOperationException($"Wybierz model do testów dla {provider}.");
    }
    private static ProviderConfiguration SelectedProvider()
    {
        var config = Settings();
        var provider = string.Equals(Environment.GetEnvironmentVariable("RAG_TEST_PROVIDER"),
            "Gemini", StringComparison.OrdinalIgnoreCase) ? "GoogleGemini" : "OpenAI";
        return new ProviderConfiguration
        {
            ProviderName = provider,
            ApiKey = config[$"RAG:{provider}:ApiKey"] ?? string.Empty,
            BaseUrl = config[$"RAG:{provider}:BaseUrl"] ?? string.Empty,
            ChatModel = Model(provider)
        };
    }

    private static (Kernel? Kernel, string? Reason) TryBuildGeminiKernel()
    {
        var cfg = Settings();

        var apiKey = cfg["RAG:GoogleGemini:ApiKey"];
        var enabled = cfg["RAG:GoogleGemini:EnableOpenAICompat"];
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (null, "Brak RAG:GoogleGemini:ApiKey w user-secrets");
        }
        if (!string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "Brak RAG:GoogleGemini:EnableOpenAICompat=true – pomijam test");
        }

        var services = new ServiceCollection();
        var kb = services.AddKernel();

        // Użyj endpointu kompatybilnego z OpenAI dla Gemini
        var baseUrl = cfg["RAG:GoogleGemini:BaseUrl"] ?? "https://generativelanguage.googleapis.com/v1beta/openai/";
        var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        // Google OpenAI compat zwykle oczekuje nagłówka x-goog-api-key
        http.DefaultRequestHeaders.Remove("Authorization");
        http.DefaultRequestHeaders.Add("x-goog-api-key", apiKey);

        kb.AddOpenAIChatCompletion(
            modelId: Model("GoogleGemini"),
            apiKey: "custom",
            httpClient: http);

        var provider = services.BuildServiceProvider();
        var kernel = provider.GetRequiredService<Kernel>();
        return (kernel, null);
    }

    private static (Kernel? Kernel, string? Reason) TryBuildOpenAIKernel()
    {
        var cfg = Settings();

        var apiKey = cfg["RAG:OpenAI:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (null, "Brak RAG:OpenAI:ApiKey w user-secrets");
        }

        var services = new ServiceCollection();
        var kb = services.AddKernel();
        kb.AddOpenAIChatCompletion(modelId: Model("OpenAI"), apiKey: apiKey);
        var provider = services.BuildServiceProvider();
        var kernel = provider.GetRequiredService<Kernel>();
        return (kernel, null);
    }

    private static RAGDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new RAGDbContext(options);
    }

    [Trait("Category", "Live")]
    [LiveFact("OpenAI")]
    public async Task LLM_CheckModelHealth_Works_With_OpenAI_Key()
    {
        var (kernel, reason) = TryBuildOpenAIKernel();
        if (kernel is null) throw new InvalidOperationException(reason);

        var logger = new Mock<ILogger<LLMService>>();
        var cfg = new Mock<RAGAdminPanel.Services.IConfigurationManager>();
        cfg.Setup(m => m.GetValidatedProviderConfigAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SelectedProvider());
        var notif = new Mock<IApiKeyNotificationService>();
        var llm = new LLMService(kernel!, logger.Object, cfg.Object, notif.Object);

        var health = await llm.CheckModelHealthAsync();
        Assert.True(health.IsAvailable);
    }

    [Trait("Category", "Live")]
    [LiveFact("Gemini")]
    public async Task LLM_CheckModelHealth_Works_With_Gemini_Key()
    {
        var (kernel, reason) = TryBuildGeminiKernel();
        if (kernel is null) throw new InvalidOperationException(reason);

        var logger = new Mock<ILogger<LLMService>>();
        var cfg2 = new Mock<RAGAdminPanel.Services.IConfigurationManager>();
        cfg2.Setup(m => m.GetValidatedProviderConfigAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(SelectedProvider());
        var notif2 = new Mock<IApiKeyNotificationService>();
        var llm = new LLMService(kernel!, logger.Object, cfg2.Object, notif2.Object);

        var health = await llm.CheckModelHealthAsync();
        Assert.True(health.IsAvailable);
    }

    [Trait("Category", "Live")]
    [LiveFact("OpenAI")]
    public async Task RAG_EndToEnd_QueryAsync_With_OpenAI_LLM()
    {
        var (kernel, reason) = TryBuildOpenAIKernel();
        if (kernel is null) throw new InvalidOperationException(reason);

        using var db = CreateDb();
        var options1 = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var factory = new TestDbFactory(options1);

        // Semantic search zwróci 1 wynik
        var fakeResults = new SemanticSearchResult
        {
            Query = "test",
            Results = new List<SearchResultItem>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    DocumentId = Guid.NewGuid(),
                    DocumentTitle = "Doc1",
                    Content = "To jest krótki fragment testowy.",
                    SimilarityScore = 0.9,
                    CreatedAt = DateTime.UtcNow
                }
            },
            Metadata = new SearchMetadata()
        };

        var semantic = new Mock<ISemanticSearchService>();
        semantic.Setup(s => s.SearchAsync(It.IsAny<string>(), It.IsAny<SearchOptions?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(fakeResults);

        var llmLogger = new Mock<ILogger<LLMService>>();
        var cfg = new Mock<RAGAdminPanel.Services.IConfigurationManager>();
        cfg.Setup(m => m.GetValidatedProviderConfigAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SelectedProvider());
        var notif = new Mock<IApiKeyNotificationService>();
        var llm = new LLMService(kernel!, llmLogger.Object, cfg.Object, notif.Object);

        var svc = new RAGService(
            documentProcessor: Mock.Of<IDocumentProcessorService>(),
            vectorStore: Mock.Of<IVectorStoreService>(),
            semanticSearch: semantic.Object,
            llmService: llm,
            embeddingService: Mock.Of<IEmbeddingService>(),
            graphDbService: Mock.Of<IGraphDatabaseService>(),
            logger: Mock.Of<ILogger<RAGService>>(),
            dbFactory: factory);

        var resp = await svc.QueryAsync("Sprawdź prostą odpowiedź", new RAGOptions
        {
            UseHybridSearch = false,
            SearchOptions = new SearchOptions { UseReranking = false },
            LLMOptions = new LLMGenerationOptions { MaxTokens = 200, Temperature = 0.1 }
        });

        Assert.False(string.IsNullOrWhiteSpace(resp.Response));
        Assert.True(resp.LLMResponse.Metadata.TokensUsed > 0);
    }

    [Trait("Category", "Live")]
    [LiveFact("Gemini")]
    public async Task RAG_EndToEnd_QueryAsync_With_Gemini_LLM()
    {
        var (kernel, reason) = TryBuildGeminiKernel();
        if (kernel is null) throw new InvalidOperationException(reason);

        using var db = CreateDb();
        var options2 = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var factory2 = new TestDbFactory(options2);

        var fakeResults = new SemanticSearchResult
        {
            Query = "test",
            Results = new List<SearchResultItem>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    DocumentId = Guid.NewGuid(),
                    DocumentTitle = "Doc1",
                    Content = "To jest krótki fragment testowy.",
                    SimilarityScore = 0.9,
                    CreatedAt = DateTime.UtcNow
                }
            },
            Metadata = new SearchMetadata()
        };

        var semantic = new Mock<ISemanticSearchService>();
        semantic.Setup(s => s.SearchAsync(It.IsAny<string>(), It.IsAny<SearchOptions?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(fakeResults);

        var llmLogger = new Mock<ILogger<LLMService>>();
        var cfg = new Mock<RAGAdminPanel.Services.IConfigurationManager>();
        cfg.Setup(m => m.GetValidatedProviderConfigAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SelectedProvider());
        var notif = new Mock<IApiKeyNotificationService>();
        var llm = new LLMService(kernel!, llmLogger.Object, cfg.Object, notif.Object);

        var svc = new RAGService(
            documentProcessor: Mock.Of<IDocumentProcessorService>(),
            vectorStore: Mock.Of<IVectorStoreService>(),
            semanticSearch: semantic.Object,
            llmService: llm,
            embeddingService: Mock.Of<IEmbeddingService>(),
            graphDbService: Mock.Of<IGraphDatabaseService>(),
            logger: Mock.Of<ILogger<RAGService>>(),
            dbFactory: factory2);

        var resp = await svc.QueryAsync("Sprawdź prostą odpowiedź (Gemini)", new RAGOptions
        {
            UseHybridSearch = false,
            SearchOptions = new SearchOptions { UseReranking = false },
            LLMOptions = new LLMGenerationOptions { MaxTokens = 200, Temperature = 0.1 }
        });

        Assert.False(string.IsNullOrWhiteSpace(resp.Response));
        Assert.True(resp.LLMResponse.Metadata.TokensUsed > 0);
    }
}
