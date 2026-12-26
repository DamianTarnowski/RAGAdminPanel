using Neo4j.Driver;
using RAGAdminPanel.Configuration;
using RAGAdminPanel.Models;
using System.Diagnostics;
using System.Text.Json;

namespace RAGAdminPanel.Services;

/// <summary>
/// Implementacja serwisu bazy grafowej używając Neo4j
/// </summary>
public sealed class Neo4jGraphDatabaseService : IGraphDatabaseService
{
    private readonly GraphConnection _connection;
    private readonly ITenantProvider _tenant;
    private readonly ILogger<Neo4jGraphDatabaseService> _logger;
    private readonly IDriver? _driver;

    public bool IsConfigured => _driver is not null;
    public bool ConsoleEnabled => _connection.EnableAdminConsole;

    public Neo4jGraphDatabaseService(GraphConnection connection, ITenantProvider tenant,
        ILogger<Neo4jGraphDatabaseService> logger)
    {
        _connection = connection;
        _tenant = tenant;
        _logger = logger;
        _driver = connection.Driver;
    }

    public async Task<bool> AddDocumentNodeAsync(Document document, CancellationToken cancellationToken = default)
    {
        if (_driver is null) return false;
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MERGE (d:Document {id: $id, tenantId: $tenantId})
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
                    ["tenantId"] = _tenant.TenantId.ToString(),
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
        if (_driver is null) return false;
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MATCH (d:Document {id: $documentId, tenantId: $tenantId})
                    MERGE (c:Chunk {id: $chunkId, tenantId: $tenantId})
                    ON CREATE SET c.content = $content,
                                  c.createdAt = $createdAt,
                                  c.metadata = $metadata
                    ON MATCH SET c.content = coalesce($content, c.content),
                                 c.metadata = coalesce($metadata, c.metadata)
                    MERGE (d)-[:CONTAINS]->(c)
                    RETURN c.id";

                var parameters = new Dictionary<string, object>
                {
                    ["tenantId"] = _tenant.TenantId.ToString(),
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
        if (_driver is null) return false;
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                // Whitelist typów relacji
                var allowed = new HashSet<string> { "RELATED_TO", "MENTIONS", "DEPENDS_ON", "CAUSES", "CONTAINS" };
                var type = allowed.Contains(relationshipType.ToUpperInvariant()) ? relationshipType.ToUpperInvariant() : "RELATED_TO";
                var query = $@"
                    MATCH (from {{id: $fromNodeId, tenantId: $tenantId}})
                    MATCH (to {{id: $toNodeId, tenantId: $tenantId}})
                    MERGE (from)-[r:{type}]->(to)
                    SET r += $properties
                    RETURN r";

                var parameters = new Dictionary<string, object>
                {
                    ["tenantId"] = _tenant.TenantId.ToString(),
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
        if (_driver is null) return [];
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MATCH (start {id: $nodeId, tenantId: $tenantId})
                    MATCH path = (start)-[*1.." + Math.Clamp(maxDepth, 1, 4) + @"]-(related)
                    WHERE all(n IN nodes(path) WHERE n.tenantId = $tenantId)
                    RETURN DISTINCT related, labels(related) as labels, properties(related) as props
                    LIMIT 50";

                var parameters = new Dictionary<string, object>
                {
                    ["tenantId"] = _tenant.TenantId.ToString(),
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
        if (_driver is null) return new GraphQueryResult { Failed = true, Summary = "Neo4j jest wyłączony." };
        var stopwatch = Stopwatch.StartNew();
        
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var values = parameters is null ? new Dictionary<string, object>() : new(parameters);
                values["tenantId"] = _tenant.TenantId.ToString();
                var result = await session.RunAsync(cypherQuery, values);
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
                Summary = "Nie udało się wykonać zapytania.",
                Failed = true
            };
        }
    }

    public async Task<List<DocumentRelationship>> AnalyzeDocumentRelationshipsAsync(string documentId, CancellationToken cancellationToken = default)
    {
        if (_driver is null) return [];
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MATCH (doc1:Document {id: $documentId, tenantId: $tenantId})
                    MATCH (doc2:Document {tenantId: $tenantId})
                    WHERE doc1 <> doc2
                    OPTIONAL MATCH path = (doc1)-[:CONTAINS]->()-[:RELATED_TO]->()<-[:CONTAINS]-(doc2)
                    WHERE all(n IN nodes(path) WHERE n.tenantId = $tenantId)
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
                    ["tenantId"] = _tenant.TenantId.ToString(),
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
        if (_driver is null) return false;
        cancellationToken.ThrowIfCancellationRequested();
        var organization = _tenant.TenantId;
        if (documents.Any(doc => doc.Id == Guid.Empty || doc.Chunks.Any(part =>
            part.Id == Guid.Empty || (part.DocumentId != Guid.Empty && part.DocumentId != doc.Id)))) return false;

        try
        {
            await using var session = _driver.AsyncSession();
            foreach (var doc in documents)
            {
                if (_tenant.TenantId != organization) return false;
                var gate = _connection.ImportGate(organization, doc.Id);
                await gate.WaitAsync(cancellationToken);
                try
                {
                    await ImportDocumentAsync(session, organization, doc, cancellationToken);
                }
                finally
                {
                    gate.Release();
                }
            }
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Nie udało się dodać dokumentów do grafu");
            return false;
        }
    }

    private static async Task ImportDocumentAsync(IAsyncSession session, Guid organization, Document doc, CancellationToken ct)
    {
        const string writeDocument = """
            MERGE (d:Document {id: $id, tenantId: $tenantId})
            ON CREATE SET d.createdAt = $createdAt
            SET d.title = $title, d.content = $content, d.metadata = $metadata,
                d.fileType = $fileType, d.sourcePath = $sourcePath, d.sourceUnits = $sourceUnits
            RETURN count(d) AS processed
            """;
        const string writeParts = """
            MATCH (d:Document {id: $id, tenantId: $tenantId})
            UNWIND $parts AS part
            MERGE (c:Chunk {id: part.id, tenantId: $tenantId})
            ON CREATE SET c.createdAt = part.createdAt, c.managedBy = 'rag-index'
            SET c.content = part.text, c.metadata = part.metadata, c.chunkIndex = part.position,
                c.startPosition = part.startPosition, c.endPosition = part.endPosition
            MERGE (d)-[link:CONTAINS]->(c)
            ON CREATE SET link.managedBy = 'rag-index'
            SET link.importId = $importId
            RETURN count(c) AS processed
            """;
        // Only retire edges previously created by this importer. Keep manual
        // additions and nodes still connected to another source or annotation.
        const string retireParts = """
            MATCH (d:Document {id:$id, tenantId:$tenantId})-[link:CONTAINS]->(c:Chunk {tenantId:$tenantId})
            WHERE link.managedBy = 'rag-index' AND link.importId <> $importId
            DELETE link
            WITH DISTINCT c
            WHERE c.managedBy = 'rag-index' AND NOT EXISTS { MATCH (c)--() }
            DELETE c
            """;

        var importId = Guid.NewGuid().ToString("N");
        var id = doc.Id.ToString();
        var tenantId = organization.ToString();
        var document = new
        {
            id, tenantId, sourceUnits = doc.Content.Length, title = doc.Title, content = doc.Content, metadata = JsonSerializer.Serialize(doc.Metadata),
            fileType = doc.FileType, sourcePath = doc.SourcePath ?? string.Empty, createdAt = doc.CreatedAt.ToString("O")
        };

        // A single transaction keeps the source and all of its passages together.
        // Batch only the parameters, so a failed batch cannot leave half a document.
        await session.ExecuteWriteAsync(async tx =>
        {
            ct.ThrowIfCancellationRequested();
            await CheckCountAsync(await tx.RunAsync(writeDocument, document), 1);
            foreach (var batch in doc.Chunks.Chunk(128))
            {
                ct.ThrowIfCancellationRequested();
                var parts = batch.Select(part => PartParameters(doc.Content, part)).ToList();
                await CheckCountAsync(await tx.RunAsync(writeParts, new { id, tenantId, parts, importId }), parts.Count);
            }
            ct.ThrowIfCancellationRequested();
            var retired = await tx.RunAsync(retireParts, new { id, tenantId, importId });
            await retired.ConsumeAsync();
            ct.ThrowIfCancellationRequested();
        }, config => config.WithTimeout(TimeSpan.FromSeconds(60)));
    }

    private static async Task CheckCountAsync(IResultCursor cursor, int expected)
    {
        var row = await cursor.SingleAsync();
        if (row["processed"].As<long>() != expected)
            throw new InvalidDataException("Graph node counts do not match the indexed source.");
    }

    private static Dictionary<string, object?> PartParameters(string content, TextChunk part)
    {
        var located = part.StartPosition >= 0 && part.EndPosition > part.StartPosition &&
            part.EndPosition <= content.Length && content.AsSpan(part.StartPosition..part.EndPosition).SequenceEqual(part.Content);
        return new()
        {
            ["id"] = part.Id.ToString(), ["text"] = part.Content,
            ["metadata"] = JsonSerializer.Serialize(part.Metadata), ["position"] = part.ChunkIndex,
            ["createdAt"] = part.CreatedAt.ToString("O"),
            ["startPosition"] = located ? part.StartPosition : null,
            ["endPosition"] = located ? part.EndPosition : null
        };
    }

    public async Task<GraphStatistics> GetGraphStatisticsAsync(CancellationToken cancellationToken = default)
    {
        if (_driver is null) return new GraphStatistics();
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var query = @"
                    MATCH (n {tenantId: $tenantId})
                    WITH coalesce(labels(n)[0], 'Other') as nodeType, count(n) as nodeCount
                    WITH collect({type: nodeType, count: nodeCount}) as nodeCounts
                    OPTIONAL MATCH ({tenantId: $tenantId})-[r]->({tenantId: $tenantId})
                    WITH nodeCounts, type(r) as relType, count(r) as relCount
                    RETURN nodeCounts, collect(CASE WHEN relType IS NOT NULL
                        THEN {type: relType, count: relCount} END) as relCounts";

                var result = await session.RunAsync(query, new { tenantId = _tenant.TenantId.ToString() });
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

                stats.Loaded = true;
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
        if (_driver is null) return false;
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
        if (_driver is null) return false;
        try
        {
            var session = _driver.AsyncSession();
            try
            {
                var result = await session.RunAsync("MATCH (n {tenantId: $tenantId}) DETACH DELETE n",
                    new { tenantId = _tenant.TenantId.ToString() });
                await result.ConsumeAsync();
                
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

    public async Task<int> DeleteDocumentAsync(string documentId, CancellationToken cancellationToken = default) =>
        await DeleteDocumentsAsync([documentId], cancellationToken);

    public async Task<int> DeleteDocumentsAsync(IEnumerable<string> documentIds, CancellationToken cancellationToken = default)
    {
        if (_driver is null) return 0;
        var ids = documentIds.Distinct().ToArray();
        if (ids.Length == 0) return 0;
        var tenantId = _tenant.TenantId.ToString();
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await using var session = _driver.AsyncSession();
            var cursor = await session.RunAsync("""
                MATCH (d:Document {tenantId: $tenantId}) WHERE d.id IN $ids
                OPTIONAL MATCH (d)-[:CONTAINS]->(part:Chunk {tenantId: $tenantId})
                WITH collect(DISTINCT d) AS docs, collect(DISTINCT part) AS parts
                WITH docs, [c IN parts WHERE NOT EXISTS {
                    MATCH (other:Document)-[:CONTAINS]->(c) WHERE NOT other IN docs
                }] AS exclusive
                FOREACH (c IN exclusive | DETACH DELETE c)
                FOREACH (d IN docs | DETACH DELETE d)
                RETURN size(docs) AS removed
                """, new { tenantId, ids });
            return (await cursor.SingleAsync())["removed"].As<int>();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Nie udało się odłączyć dokumentów od grafu");
            return 0;
        }
    }
}
