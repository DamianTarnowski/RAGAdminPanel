using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using RAGAdminPanel.Data;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public class RAGGraphExpansionTests
{
    private RAGDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new RAGDbContext(options);
    }

    // TODO: run this scenario against an explicitly configured provider instead of the legacy test double.
    [Trait("Category", "LegacyProvider")]
    [Fact(Skip = "Ten scenariusz wymaga zastąpienia symulacji odpowiedzi testem z rzeczywistym dostawcą.")]
    public async Task QueryAsync_Inserts_GraphFacts_When_PreSuggests_GraphExpansion()
    {
        using var db = CreateDb();

        var docResult = new SemanticSearchResult
        {
            Results = new List<SearchResultItem>
            {
                new() { Id = Guid.NewGuid(), DocumentId = Guid.NewGuid(), DocumentTitle = "Doc", Content = "ctx", SimilarityScore = 0.8, CreatedAt = DateTime.UtcNow }
            },
            Metadata = new SearchMetadata()
        };

        var semantic = new Mock<ISemanticSearchService>();
        semantic.Setup(s => s.SearchAsync(It.IsAny<string>(), It.IsAny<SearchOptions?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(docResult);

        var llm = new Mock<ILLMService>();
        llm.Setup(l => l.AnalyzeAndImproveQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new QueryImprovementSuggestion
           {
               OriginalQuery = "q",
               ImprovedQuery = "q",
               NeedGraphExpansion = true,
               Entities = new List<string> { "SSL" }
           });
        llm.Setup(l => l.GenerateResponseAsync(It.IsAny<string>(), It.IsAny<List<SearchResultItem>>(), It.IsAny<LLMGenerationOptions?>(), It.IsAny<CancellationToken>()))
           .ReturnsAsync(new LLMResponse { Response = "ok", Confidence = 0.7, Metadata = new GenerationMetadata() });

        var graph = new Mock<IGraphDatabaseService>();
        graph.Setup(g => g.ExecuteCypherQueryAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, object>?>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(new GraphQueryResult
             {
                 Columns = new List<string> { "name", "related" },
                 Records = new List<Dictionary<string, object>>
                 {
                     new()
                     {
                         ["name"] = "SSL",
                         ["related"] = new List<object> { "TLS", "cert" }
                     }
                 }
             });

        var options2 = new DbContextOptionsBuilder<RAGDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var factory = new TestDbFactory(options2);
        var svc = new RAGService(
            documentProcessor: Mock.Of<IDocumentProcessorService>(),
            vectorStore: Mock.Of<IVectorStoreService>(),
            semanticSearch: semantic.Object,
            llmService: llm.Object,
            embeddingService: Mock.Of<IEmbeddingService>(),
            graphDbService: graph.Object,
            logger: Mock.Of<ILogger<RAGService>>(),
            dbFactory: factory);

        var resp = await svc.QueryAsync("powiedz o tym", new RAGOptions { UseHybridSearch = false });

        Assert.NotEmpty(resp.SearchResults.Results);
        var first = resp.SearchResults.Results.First();
        Assert.StartsWith("Graph:", first.DocumentTitle);
        Assert.Contains("Powiązane:", first.Content);
        Assert.True(first.Metadata.TryGetValue("graph_entity", out var ge) && (ge?.ToString() == "SSL"));
    }
}


