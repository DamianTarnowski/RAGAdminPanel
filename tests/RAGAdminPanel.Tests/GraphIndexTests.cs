using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RAGAdminPanel.Configuration;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class GraphIndexTests
{
    private sealed class GraphFactAttribute : FactAttribute
    {
        public GraphFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("RAG_TEST_GRAPH_DISPOSABLE") != "1")
                Skip = "Test wymaga jednorazowej, lokalnej bazy Neo4j.";
        }
    }

    private static GraphConnection Open()
    {
        var address = Environment.GetEnvironmentVariable("RAG_TEST_GRAPH_URI");
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || !uri.IsLoopback ||
            uri.Scheme != "bolt" || uri.Port <= 0 || !GraphDatabaseConfig.IsValidAddress(address))
            throw new InvalidOperationException("Set RAG_TEST_GRAPH_URI to the local test instance.");
        var graph = new GraphDatabaseConfig
        {
            ConnectionString = address,
            Username = Environment.GetEnvironmentVariable("RAG_TEST_GRAPH_USERNAME") ?? string.Empty,
            Password = Environment.GetEnvironmentVariable("RAG_TEST_GRAPH_PASSWORD") ?? string.Empty
        };
        Assert.True(graph.IsConfigured);
        return new GraphConnection(Options.Create(new RAGConfiguration { GraphDatabase = graph }));
    }

    private static Neo4jGraphDatabaseService For(GraphConnection connection, Guid tenant) =>
        new(connection, new TenantProvider { TenantId = tenant }, NullLogger<Neo4jGraphDatabaseService>.Instance);

    [GraphFact]
    [Trait("Category", "Neo4j")]
    public async Task Repeated_indexing_keeps_original_fragments_and_adds_no_inferred_links()
    {
        await using var connection = Open();
        var graph = For(connection, Guid.NewGuid());
        Assert.True(await graph.TestConnectionAsync());
        var first = new Document
        {
            Title = "Stan rzeki", Content = "Rano było pochmurno. Potem wyszło słońce.", FileType = "txt"
        };
        first.Chunks =
        [
            new() { DocumentId = first.Id, ChunkIndex = 0, Content = "Rano było pochmurno." },
            new() { DocumentId = first.Id, ChunkIndex = 1, Content = "Potem wyszło słońce." }
        ];
        var second = new Document { Title = "Szkic brzegu", Content = "Czapla", FileType = "txt" };
        var parameters = new Dictionary<string, object> { ["ids"] = new[] { first.Id.ToString(), second.Id.ToString() } };
        try
        {
            for (var pass = 0; pass < 2; pass++)
            {
                Assert.True(await graph.BuildKnowledgeGraphAsync([first, second]));
                var rows = await graph.ExecuteCypherQueryAsync("""
                    MATCH (d:Document)-[:CONTAINS]->(c:Chunk)
                    WHERE d.id IN $ids
                    RETURN d.id AS source, c.id AS part, c.content AS text
                    """, parameters);
                Assert.Equal(2, rows.TotalRecords);
                foreach (var chunk in first.Chunks)
                {
                    var row = Assert.Single(rows.Records, item => item["part"]?.ToString() == chunk.Id.ToString());
                    Assert.Equal(first.Id.ToString(), row["source"]);
                    Assert.Equal(chunk.Content, row["text"]);
                }

                var summary = await graph.ExecuteCypherQueryAsync("""
                    MATCH (d:Document) WHERE d.id IN $ids
                    OPTIONAL MATCH (d)-[r]->(other:Document) WHERE other.id IN $ids
                    RETURN count(DISTINCT d) AS docs, count(r) AS links
                    """, parameters);
                var result = Assert.Single(summary.Records);
                Assert.Equal(2L, result["docs"]);
                Assert.Equal(0L, result["links"]);
            }
        }
        finally
        {
            await RemoveTestDocumentsAsync(graph, parameters);
        }
    }

    [GraphFact]
    [Trait("Category", "Neo4j")]
    public async Task A_long_single_passage_keeps_its_text_and_existing_id()
    {
        await using var connection = Open();
        var graph = For(connection, Guid.NewGuid());
        var doc = new Document { Title = "Dziennik", Content = new string('ą', 321) + " przy wodzie" };
        doc.Chunks = [new() { DocumentId = doc.Id, Content = doc.Content }];
        var parameters = new Dictionary<string, object> { ["ids"] = new[] { doc.Id.ToString() } };
        try
        {
            Assert.True(await graph.BuildKnowledgeGraphAsync([doc]));
            var rows = await graph.ExecuteCypherQueryAsync("""
                MATCH (d:Document)-[:CONTAINS]->(c:Chunk) WHERE d.id IN $ids
                RETURN c.id AS part, c.content AS text
                """, parameters);
            var row = Assert.Single(rows.Records);
            Assert.Equal(doc.Content, row["text"]);
            Assert.Equal(doc.Chunks[0].Id.ToString(), row["part"]);
        }
        finally
        {
            await RemoveTestDocumentsAsync(graph, parameters);
        }
    }

    [GraphFact]
    [Trait("Category", "Neo4j")]
    public async Task ReimportsUseOnePoolAndKeepDifferentOrganizationsSeparate()
    {
        await using var connection = Open();
        var tenant = Guid.NewGuid();
        var first = For(connection, tenant);
        var anotherEditor = For(connection, tenant);
        var second = For(connection, Guid.NewGuid());
        var document = new Document { Title = "Pomiar", Content = "Wysokość wody" };
        var id = document.Id.ToString();
        try
        {
            Assert.True(await first.BuildKnowledgeGraphAsync([document]));
            var empty = await first.GetGraphStatisticsAsync();
            Assert.Equal(1, empty.DocumentNodes);
            Assert.Equal(0, empty.TotalRelationships);
            var source = Assert.Single(await GraphLibrary.ReadAsync(first, CancellationToken.None));
            Assert.Equal(document.Title, source.Title);
            Assert.Empty(source.Passages);
            Assert.Empty(await GraphLibrary.ReadAsync(second, CancellationToken.None));
            Assert.Equal(0, (await second.GetGraphStatisticsAsync()).TotalNodes);

            var part = new TextChunk { DocumentId = document.Id, StartPosition = 0, EndPosition = 8, Content = "Wysokość" };
            document.Chunks = [part];
            var writes = await Task.WhenAll(first.BuildKnowledgeGraphAsync([document]),
                anotherEditor.BuildKnowledgeGraphAsync([document]));
            Assert.All(writes, value => Assert.True(value));
            Assert.Equal(1, (await first.GetGraphStatisticsAsync()).TotalRelationships);
            Assert.True(await second.BuildKnowledgeGraphAsync([document]));

            document.Content = "Późniejszy odczyt";
            part.Content = "Późniejszy";
            part.EndPosition = 2;
            Assert.True(await first.BuildKnowledgeGraphAsync([document]));
            const string query = """
                MATCH (d:Document {id:$id, tenantId:$tenantId})-[:CONTAINS]->(c:Chunk {tenantId:$tenantId})
                RETURN c.content AS text, c.startPosition AS start, c.endPosition AS finish
                """;
            var param = new Dictionary<string, object> { ["id"] = id };
            var updated = Assert.Single((await first.ExecuteCypherQueryAsync(query, param)).Records);
            Assert.Equal("Późniejszy", updated["text"]);
            Assert.Null(updated["start"]);
            Assert.Null(updated["finish"]);
            var preserved = Assert.Single((await second.ExecuteCypherQueryAsync(query, param)).Records);
            Assert.Equal("Wysokość", preserved["text"]);
            Assert.Equal(0L, preserved["start"]);
            Assert.Equal(8L, preserved["finish"]);
            var original = Assert.Single(await GraphLibrary.ReadAsync(second, CancellationToken.None));
            var passage = Assert.Single(original.Passages);
            Assert.Equal("Wysokość", passage.Excerpt);
            Assert.Equal(0, passage.Start);
            Assert.Equal(8, passage.End);
            var modified = Assert.Single(await GraphLibrary.ReadAsync(first, CancellationToken.None));
            Assert.Null(Assert.Single(modified.Passages).Start);

            Assert.Equal(1, await first.DeleteDocumentAsync(id));
            Assert.Equal(0, await first.DeleteDocumentAsync(id));
            Assert.Equal(0, (await first.GetGraphStatisticsAsync()).TotalNodes);
            Assert.Equal(2, (await second.GetGraphStatisticsAsync()).TotalNodes);
        }
        finally
        {
            await first.DeleteDocumentAsync(id);
            await second.DeleteDocumentAsync(id);
        }
    }

    [GraphFact]
    [Trait("Category", "Neo4j")]
    public async Task BatchesSpanTheWholeDocumentAndCancellationNeverStartsAWrite()
    {
        await using var connection = Open();
        var graph = For(connection, Guid.NewGuid());
        var doc = new Document { Title = "Odczyty", Content = "Próba" };
        doc.Chunks = [.. Enumerable.Range(0, 257).Select(index =>
            new TextChunk { DocumentId = doc.Id, Content = doc.Content, ChunkIndex = index })];
        try
        {
            using var stop = new CancellationTokenSource();
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                graph.BuildKnowledgeGraphAsync([doc], stop.Token));
            doc.Chunks[0].DocumentId = Guid.NewGuid();
            Assert.False(await graph.BuildKnowledgeGraphAsync([doc]));
            Assert.Equal(0, (await graph.GetGraphStatisticsAsync()).TotalNodes);
            doc.Chunks[0].DocumentId = doc.Id;
            Assert.True(await graph.BuildKnowledgeGraphAsync([doc]));
            var stats = await graph.GetGraphStatisticsAsync();
            Assert.Equal(1, stats.DocumentNodes);
            Assert.Equal(doc.Chunks.Count, stats.ChunkNodes);
            Assert.Equal(doc.Chunks.Count, stats.TotalRelationships);
            var source = Assert.Single(await GraphLibrary.ReadAsync(graph, CancellationToken.None));
            Assert.Equal(doc.Chunks.Count, source.Count);
            Assert.Equal(GraphLibrary.SampleLimit, source.Passages.Count);
            Assert.Equal(doc.Chunks[0].Id.ToString(), source.Passages[0].Id);
        }
        finally
        {
            await graph.DeleteDocumentAsync(doc.Id.ToString());
        }
    }

    [GraphFact]
    [Trait("Category", "Neo4j")]
    public async Task ReindexReplacesOnlyThePassagesManagedByImport()
    {
        await using var connection = Open();
        var graph = For(connection, Guid.NewGuid());
        var document = new Document { Title = "Dziennik", Content = "Brzeg rzeki." };
        var id = document.Id.ToString();
        var manualId = Guid.NewGuid().ToString();
        var original = new TextChunk { DocumentId = document.Id, Content = document.Content };
        document.Chunks = [original];
        try
        {
            Assert.True(await graph.BuildKnowledgeGraphAsync([document]));
            Assert.True(await graph.AddChunkNodeAsync(manualId, id, "Dopisek redakcji"));

            document.Content = "Porywisty wiatr nad wodą.";
            var replacement = new TextChunk
            {
                DocumentId = document.Id, Content = document.Content, StartPosition = 0,
                EndPosition = document.Content.Length
            };
            document.Chunks = [replacement];
            Assert.True(await graph.BuildKnowledgeGraphAsync([document]));
            var source = Assert.Single(await GraphLibrary.ReadAsync(graph, CancellationToken.None));
            Assert.Equal(2, source.Count);
            Assert.Contains(source.Passages, part => part.Id == manualId);
            Assert.Contains(source.Passages, part => part.Id == replacement.Id.ToString() && part.Excerpt == document.Content);
            Assert.DoesNotContain(source.Passages, part => part.Id == original.Id.ToString());
            Assert.Equal(2, (await graph.GetGraphStatisticsAsync()).ChunkNodes);

            document.Chunks.Clear();
            Assert.True(await graph.BuildKnowledgeGraphAsync([document]));
            var remaining = Assert.Single(await GraphLibrary.ReadAsync(graph, CancellationToken.None));
            Assert.Equal(manualId, Assert.Single(remaining.Passages).Id);
        }
        finally
        {
            await graph.DeleteDocumentAsync(id);
        }
    }

    private static async Task RemoveTestDocumentsAsync(IGraphDatabaseService graph, Dictionary<string, object> parameters)
    {
        var result = await graph.ExecuteCypherQueryAsync("""
            MATCH (d:Document) WHERE d.id IN $ids
            OPTIONAL MATCH (d)-[:CONTAINS]->(c:Chunk)
            WITH collect(DISTINCT d) AS docs, collect(DISTINCT c) AS parts
            FOREACH (part IN parts | DETACH DELETE part)
            FOREACH (doc IN docs | DETACH DELETE doc)
            RETURN size(docs) AS removed
            """, parameters);
        Assert.Single(result.Records);
    }
}
