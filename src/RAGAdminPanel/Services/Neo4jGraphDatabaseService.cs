using Neo4j.Driver;
using RAGAdminPanel.Configuration;
using RAGAdminPanel.Models;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Text.Json;

namespace RAGAdminPanel.Services;

/// <summary>
/// Implementacja serwisu bazy grafowej używając Neo4j
/// </summary>
public class Neo4jGraphDatabaseService : IGraphDatabaseService, IDisposable
{
    private readonly IDriver _driver;
    private readonly GraphDatabaseConfig _config;
    private readonly ILogger<Neo4jGraphDatabaseService> _logger;

    public Neo4jGraphDatabaseService(
        IOptionsSnapshot<RAGConfiguration> ragConfig,
        ILogger<Neo4jGraphDatabaseService> logger)
    {
        _config = ragConfig.Value.GraphDatabase;
        _logger = logger;

        try
        {
            _driver = GraphDatabase.Driver(_config.ConnectionString, 
                AuthTokens.Basic(_config.Username, _config.Password));
            
            _logger.LogInformation("Połączono z Neo4j: {ConnectionString}", _config.ConnectionString);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas łączenia z Neo4j");
            throw;
        }
    }

    public async Task<bool> AddDocumentNodeAsync(Document document, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MERGE (d:Document { id: $id })
                    ON CREATE SET d.title = $title,
                                  d.content = $content,
                                  d.fileType = $fileType,
                                  d.sourcePath = $sourcePath,
                                  d.createdAt = $createdAt,
                                  d.metadata = $metadata
                    ON MATCH SET d.title = coalesce($title, d.title),
                                 d.content = coalesce($content, d.content),
                                 d.fileType = coalesce($fileType, d.fileType),
                                 d.sourcePath = coalesce($sourcePath, d.sourcePath),
                                 d.metadata = coalesce($metadata, d.metadata)
                    RETURN d.id";

                var parameters = new Dictionary<string, object>
                {
                    ["id"] = document.Id.ToString(),
                    ["title"] = document.Title,
                    ["content"] = document.Content,
                    ["fileType"] = document.FileType ?? "",
                    ["sourcePath"] = document.SourcePath ?? "",
                    ["createdAt"] = document.CreatedAt.ToString("yyyy-MM-ddTHH:mm:ss"),
                    ["metadata"] = JsonSerializer.Serialize(document.Metadata)
                };

                var result = await session.RunAsync(query, parameters);
                var recordExists = await result.FetchAsync();
                
                _logger.LogDebug("Dodano dokument do grafu: {DocumentId}", document.Id);
                return recordExists;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas dodawania dokumentu do grafu: {DocumentId}", document.Id);
            return false;
        }
    }

    public async Task<bool> AddChunkNodeAsync(string chunkId, string documentId, string content, 
        Dictionary<string, object>? metadata = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MATCH (d:Document {id: $documentId})
                    MERGE (c:Chunk { id: $chunkId })
                    ON CREATE SET c.content = $content,
                                  c.createdAt = $createdAt,
                                  c.metadata = $metadata
                    ON MATCH SET c.content = coalesce($content, c.content),
                                 c.metadata = coalesce($metadata, c.metadata)
                    MERGE (d)-[:CONTAINS]->(c)
                    RETURN c.id";

                var parameters = new Dictionary<string, object>
                {
                    ["chunkId"] = chunkId,
                    ["documentId"] = documentId,
                    ["content"] = content,
                    ["createdAt"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss"),
                    ["metadata"] = JsonSerializer.Serialize(metadata ?? new Dictionary<string, object>())
                };

                var result = await session.RunAsync(query, parameters);
                var recordExists = await result.FetchAsync();
                
                _logger.LogDebug("Dodano chunk do grafu: {ChunkId}", chunkId);
                return recordExists;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas dodawania chunk do grafu: {ChunkId}", chunkId);
            return false;
        }
    }

    public async Task<bool> CreateRelationshipAsync(string fromNodeId, string toNodeId, string relationshipType, 
        Dictionary<string, object>? properties = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                // Whitelist typów relacji
                var allowed = new HashSet<string> { "RELATED_TO", "MENTIONS", "DEPENDS_ON", "CAUSES", "CONTAINS" };
                var type = allowed.Contains(relationshipType.ToUpperInvariant()) ? relationshipType.ToUpperInvariant() : "RELATED_TO";
                var query = $@"
                    MATCH (from {{id: $fromNodeId}})
                    MATCH (to {{id: $toNodeId}})
                    MERGE (from)-[r:{type}]->(to)
                    SET r += $properties
                    RETURN r";

                var parameters = new Dictionary<string, object>
                {
                    ["fromNodeId"] = fromNodeId,
                    ["toNodeId"] = toNodeId,
                    ["properties"] = properties ?? new Dictionary<string, object>()
                };

                var result = await session.RunAsync(query, parameters);
                var recordExists = await result.FetchAsync();
                
                _logger.LogDebug("Utworzono relację: {FromId} -[{Type}]-> {ToId}", fromNodeId, relationshipType, toNodeId);
                return recordExists;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas tworzenia relacji: {FromId} -> {ToId}", fromNodeId, toNodeId);
            return false;
        }
    }

    public async Task<List<GraphNode>> FindRelatedNodesAsync(string nodeId, int maxDepth = 2, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MATCH (start {id: $nodeId})
                    MATCH (start)-[r*1.." + maxDepth + @"]-(related)
                    RETURN DISTINCT related, labels(related) as labels, properties(related) as props
                    LIMIT 50";

                var parameters = new Dictionary<string, object>
                {
                    ["nodeId"] = nodeId
                };

                var result = await session.RunAsync(query, parameters);
                var nodes = new List<GraphNode>();

                await result.ForEachAsync(record =>
                {
                    var node = record["related"].As<INode>();
                    var labels = record["labels"].As<List<object>>();
                    var props = record["props"].As<Dictionary<string, object>>();

                    nodes.Add(new GraphNode
                    {
                        Id = props.GetValueOrDefault("id", "").ToString() ?? "",
                        Label = labels.FirstOrDefault()?.ToString() ?? "",
                        Type = labels.FirstOrDefault()?.ToString() ?? "",
                        Properties = props
                    });
                });

                _logger.LogDebug("Znaleziono {Count} powiązanych węzłów dla {NodeId}", nodes.Count, nodeId);
                return nodes;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas wyszukiwania powiązanych węzłów: {NodeId}", nodeId);
            return new List<GraphNode>();
        }
    }

    public async Task<GraphQueryResult> ExecuteCypherQueryAsync(string cypherQuery, Dictionary<string, object>? parameters = null, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var result = await session.RunAsync(cypherQuery, parameters ?? new Dictionary<string, object>());
                var records = new List<Dictionary<string, object>>();
                var columns = new List<string>();

                await result.ForEachAsync(record =>
                {
                    if (!columns.Any())
                    {
                        columns.AddRange(record.Keys);
                    }

                    var recordDict = new Dictionary<string, object>();
                    foreach (var key in record.Keys)
                    {
                        recordDict[key] = record[key];
                    }
                    records.Add(recordDict);
                });

                stopwatch.Stop();

                _logger.LogDebug("Wykonano zapytanie Cypher, zwrócono {Count} rekordów w {Time}ms", 
                    records.Count, stopwatch.ElapsedMilliseconds);

                return new GraphQueryResult
                {
                    Records = records,
                    Columns = columns,
                    ExecutionTime = stopwatch.Elapsed,
                    TotalRecords = records.Count,
                    Summary = $"Returned {records.Count} records"
                };
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex, "Błąd podczas wykonywania zapytania Cypher: {Query}", cypherQuery);
            
            return new GraphQueryResult
            {
                ExecutionTime = stopwatch.Elapsed,
                Summary = $"Error: {ex.Message}"
            };
        }
    }

    public async Task<List<DocumentRelationship>> AnalyzeDocumentRelationshipsAsync(string documentId, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MATCH (doc1:Document {id: $documentId})
                    MATCH (doc2:Document)
                    WHERE doc1 <> doc2
                    OPTIONAL MATCH path = (doc1)-[:CONTAINS]->()-[:RELATED_TO]->()<-[:CONTAINS]-(doc2)
                    WITH doc1, doc2, count(path) as sharedConcepts
                    WHERE sharedConcepts > 0
                    RETURN doc2.id as relatedDocId, 
                           doc2.title as relatedDocTitle,
                           sharedConcepts,
                           'CONCEPTUAL_SIMILARITY' as relationshipType
                    ORDER BY sharedConcepts DESC
                    LIMIT 10";

                var parameters = new Dictionary<string, object>
                {
                    ["documentId"] = documentId
                };

                var result = await session.RunAsync(query, parameters);
                var relationships = new List<DocumentRelationship>();

                await result.ForEachAsync(record =>
                {
                    relationships.Add(new DocumentRelationship
                    {
                        FromDocumentId = documentId,
                        ToDocumentId = record["relatedDocId"].As<string>(),
                        RelationshipType = record["relationshipType"].As<string>(),
                        Strength = record["sharedConcepts"].As<int>() / 10.0, // Normalize to 0-1
                        Description = $"Shared {record["sharedConcepts"].As<int>()} concepts"
                    });
                });

                _logger.LogDebug("Znaleziono {Count} relacji dla dokumentu {DocumentId}", relationships.Count, documentId);
                return relationships;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas analizy relacji dokumentu: {DocumentId}", documentId);
            return new List<DocumentRelationship>();
        }
    }

    public async Task<bool> BuildKnowledgeGraphAsync(List<Document> documents, CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogInformation("Rozpoczynanie budowy grafu wiedzy dla {Count} dokumentów", documents.Count);

            // Dodaj wszystkie dokumenty
            foreach (var document in documents)
            {
                await AddDocumentNodeAsync(document, cancellationToken);
                
                // Dodaj chunki dla każdego dokumentu (symulacja)
                for (int i = 0; i < 5; i++)
                {
                    var chunkId = Guid.NewGuid().ToString();
                    var chunkContent = document.Content.Length > 200 
                        ? document.Content.Substring(i * 200, Math.Min(200, document.Content.Length - i * 200))
                        : document.Content;
                        
                    await AddChunkNodeAsync(chunkId, document.Id.ToString(), chunkContent, cancellationToken: cancellationToken);
                }
            }

            // Twórz relacje między podobnymi dokumentami (prosta heurystyka)
            for (int i = 0; i < documents.Count; i++)
            {
                for (int j = i + 1; j < documents.Count; j++)
                {
                    var doc1 = documents[i];
                    var doc2 = documents[j];
                    
                    // Prosta analiza podobieństwa na podstawie tytułów/typów
                    if (doc1.FileType == doc2.FileType || 
                        doc1.Title.Split(' ').Any(word => doc2.Title.Contains(word, StringComparison.OrdinalIgnoreCase)))
                    {
                        await CreateRelationshipAsync(doc1.Id.ToString(), doc2.Id.ToString(), "RELATED_TO", 
                            new Dictionary<string, object> { ["similarity"] = 0.7 }, cancellationToken);
                    }
                }
            }

            _logger.LogInformation("Ukończono budowę grafu wiedzy");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas budowy grafu wiedzy");
            return false;
        }
    }

    public async Task<GraphStatistics> GetGraphStatisticsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MATCH (n)
                    WITH labels(n)[0] as nodeType, count(n) as nodeCount
                    WITH collect({type: nodeType, count: nodeCount}) as nodeCounts
                    MATCH ()-[r]->()
                    WITH nodeCounts, type(r) as relType, count(r) as relCount
                    RETURN nodeCounts, collect({type: relType, count: relCount}) as relCounts";

                var result = await session.RunAsync(query);
                var stats = new GraphStatistics();

                if (await result.FetchAsync())
                {
                    var record = result.Current;
                    var nodeCounts = record["nodeCounts"].As<List<Dictionary<string, object>>>();
                    var relCounts = record["relCounts"].As<List<Dictionary<string, object>>>();

                    foreach (var nodeCount in nodeCounts)
                    {
                        var type = nodeCount["type"].As<string>();
                        var count = nodeCount["count"].As<int>();
                        
                        stats.NodeTypeCount[type] = count;
                        stats.TotalNodes += count;

                        if (type == "Document") stats.DocumentNodes = count;
                        else if (type == "Chunk") stats.ChunkNodes = count;
                        else if (type == "Concept") stats.ConceptNodes = count;
                    }

                    foreach (var relCount in relCounts)
                    {
                        var type = relCount["type"].As<string>();
                        var count = relCount["count"].As<int>();
                        
                        stats.RelationshipTypeCount[type] = count;
                        stats.TotalRelationships += count;
                    }
                }

                stats.LastUpdated = TimeSpan.Zero;
                
                _logger.LogDebug("Pobrano statystyki grafu: {Nodes} węzłów, {Relationships} relacji", 
                    stats.TotalNodes, stats.TotalRelationships);

                return stats;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas pobierania statystyk grafu");
            return new GraphStatistics();
        }
    }

    public async Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var result = await session.RunAsync("RETURN 1 as test");
                var success = await result.FetchAsync();
                
                _logger.LogDebug("Test połączenia z Neo4j: {Success}", success);
                return success;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas testowania połączenia z Neo4j");
            return false;
        }
    }

    public async Task<bool> ClearGraphAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                await session.RunAsync("MATCH (n) DETACH DELETE n");
                
                _logger.LogInformation("Wyczyszczono graf Neo4j");
                return true;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas czyszczenia grafu");
            return false;
        }
    }

    public async Task<int> DeleteDocumentAsync(string documentId, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MATCH (d:Document {id: $id})
                    OPTIONAL MATCH (d)-[r]-()
                    WITH d, collect(r) AS rels
                    FOREACH (r IN rels | DELETE r)
                    DETACH DELETE d
                    RETURN 1 as deleted";

                var result = await session.RunAsync(query, new Dictionary<string, object> { ["id"] = documentId });
                var ok = await result.FetchAsync();
                return ok ? 1 : 0;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas usuwania dokumentu z grafu: {DocumentId}", documentId);
            return 0;
        }
    }

    public async Task<int> DeleteDocumentsAsync(IEnumerable<string> documentIds, CancellationToken cancellationToken = default)
    {
        try
        {
            var ids = documentIds.Distinct().ToArray();
            if (ids.Length == 0) return 0;
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    UNWIND $ids AS did
                    MATCH (d:Document {id: did})
                    OPTIONAL MATCH (d)-[r]-()
                    WITH d, collect(r) AS rels
                    FOREACH (r IN rels | DELETE r)
                    DETACH DELETE d
                    RETURN count(*) as deletedCount";

                var result = await session.RunAsync(query, new Dictionary<string, object> { ["ids"] = ids });
                if (await result.FetchAsync())
                {
                    return  ids.Length; // best‑effort
                }
                return 0;
            }
            finally
            {
                await session.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas batch usuwania dokumentów z grafu");
            return 0;
        }
    }

    public void Dispose()
    {
        _driver?.Dispose();
    }
}
