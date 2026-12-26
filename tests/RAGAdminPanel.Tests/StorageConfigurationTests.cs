using Microsoft.Extensions.DependencyInjection;
using RAGAdminPanel.Configuration;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class StorageConfigurationTests
{
    [Fact]
    public void The_server_requires_an_explicit_database()
    {
        var config = new RAGConfiguration();
        Assert.Empty(config.PostgreSQL.ConnectionString);
        Assert.True(config.GraphDatabase.IsEmpty);
        Assert.False(config.GraphDatabase.IsConfigured);
        Assert.Contains("RAG__PostgreSQL__ConnectionString", config.StorageConfigurationError());
    }

    [Fact]
    public void The_graph_cannot_be_enabled_by_just_one_field()
    {
        var config = new RAGConfiguration();
        Assert.Null(config.GraphDatabase.ConfigurationError());

        config.GraphDatabase.Username = nameof(GraphDatabaseConfig.Username);
        Assert.False(config.GraphDatabase.IsEmpty);
        Assert.False(config.GraphDatabase.IsConfigured);
        Assert.Contains("RAG__GraphDatabase__ConnectionString", config.GraphDatabase.ConfigurationError());
        config.GraphDatabase.Provider = "None";
        Assert.Null(config.GraphDatabase.ConfigurationError());
        Assert.False(config.GraphDatabase.IsConfigured);
    }

    [Theory]
    [InlineData("bolt://graph.example.test:7687", true)]
    [InlineData("neo4j+s://graph.example.test", true)]
    [InlineData("neo4j+ssc://graph.example.test", true)]
    [InlineData("http://graph.example.test:7474", false)]
    [InlineData("graph.example.test", false)]
    [InlineData("bolt://graph.example.test/service", false)]
    [InlineData("bolt://graph.example.test:0", false)]
    public void Validate_the_driver_scheme_before_startup(string address, bool valid) =>
        Assert.Equal(valid, GraphDatabaseConfig.IsValidAddress(address));

    [Fact]
    public async Task Disabled_graph_neither_connects_nor_reports_success()
    {
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddOptions()
            .AddSingleton<GraphConnection>()
            .AddScoped<ITenantProvider, TenantProvider>()
            .AddScoped<IGraphDatabaseService, Neo4jGraphDatabaseService>()
            .BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var graph = scope.ServiceProvider.GetRequiredService<IGraphDatabaseService>();

        await using var second = provider.CreateAsyncScope();
        Assert.NotSame(graph, second.ServiceProvider.GetRequiredService<IGraphDatabaseService>());
        Assert.Same(scope.ServiceProvider.GetRequiredService<GraphConnection>(),
            second.ServiceProvider.GetRequiredService<GraphConnection>());
        Assert.False(graph.IsConfigured);
        Assert.False(await graph.TestConnectionAsync());
        var result = await graph.ExecuteCypherQueryAsync("RETURN 1");
        Assert.Empty(result.Records);
        Assert.Equal(0, result.TotalRecords);
        Assert.Contains("wyłączony", result.Summary);
        Assert.False(await graph.BuildKnowledgeGraphAsync([]));
        Assert.Empty(await graph.FindRelatedNodesAsync("example"));
        Assert.Empty(await graph.AnalyzeDocumentRelationshipsAsync("example"));
        var summary = await graph.GetGraphStatisticsAsync();
        Assert.Equal(0, summary.TotalRelationships);
        Assert.Equal(0, summary.TotalNodes);
    }
}
