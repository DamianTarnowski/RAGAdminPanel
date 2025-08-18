using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RAGAdminPanel.Data;
using RAGAdminPanel.Data.Entities;
using RAGAdminPanel.Models;
using System.Diagnostics;
using System.Text.Json;
using Pgvector;
using RAGAdminPanel.Configuration;

namespace RAGAdminPanel.Services;

/// <summary>
/// Implementacja serwisu vector store z PostgreSQL + pgvector
/// </summary>
public class VectorStoreService : IVectorStoreService
{
    private readonly IDbContextFactory<RAGDbContext> _dbFactory;
    private readonly ILogger<VectorStoreService> _logger;
    private readonly RAGConfiguration _config;
    private readonly ITenantProvider _tenantProvider;

    public VectorStoreService(IDbContextFactory<RAGDbContext> dbFactory, ILogger<VectorStoreService> logger, IOptions<RAGConfiguration> config, ITenantProvider tenantProvider)
    {
        _dbFactory = dbFactory;
        _logger = logger;
        _config = config.Value;
        _tenantProvider = tenantProvider;
    }

    #region Document Operations

    public async Task<Guid> StoreDocumentAsync(Models.Document document, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Zapisywanie dokumentu: {Title}", document.Title);

        // Upewnij się, że metadane zawierają informację o rozmiarze pliku
        try
        {
            document.Metadata["fileSizeBytes"] = document.FileSizeBytes;
        }
        catch { }

        var entity = new DocumentEntity
        {
            TenantId = _tenantProvider.TenantId,
            Id = document.Id,
            Title = document.Title,
            Content = document.Content,
            SourcePath = document.SourcePath,
            FileType = document.FileType,
            Metadata = JsonSerializer.Serialize(document.Metadata),
            CreatedAt = document.CreatedAt,
            UpdatedAt = document.UpdatedAt
        };

        await using (var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken))
        {
            db.Documents.Add(entity);
            await db.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation("Zapisano dokument {DocumentId} z {ChunkCount} chunkami", 
            document.Id, document.Chunks.Count);

        return entity.Id;
    }

    public async Task<Models.Document?> GetDocumentAsync(Guid documentId, bool includeEmbeddings = false, CancellationToken cancellationToken = default)
    {
        await using var db1 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var query = db1.Documents.AsNoTracking().AsQueryable();

        if (includeEmbeddings)
        {
            query = query.Include(d => d.Embeddings);
        }

        var entity = await query.FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);

        if (entity == null)
            return null;

        var document = MapToDocument(entity);

        if (includeEmbeddings && entity.Embeddings.Any())
        {
            // Deduplicate potential double-saved embeddings (by ChunkIndex)
            var uniqueEmbeddings = entity.Embeddings
                .OrderBy(e => e.ChunkIndex)
                .GroupBy(e => e.ChunkIndex)
                .Select(g => g.First())
                .ToList();

            document.Chunks = uniqueEmbeddings
                .Select(MapToTextChunk)
                .ToList();
        }

        return document;
    }

    public async Task<List<Models.Document>> GetDocumentsAsync(int skip = 0, int take = 100, CancellationToken cancellationToken = default)
    {
        await using var db2 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var entities = await db2.Documents.AsNoTracking()
            .OrderByDescending(d => d.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

        // Pobierz liczbę embeddingów (chunków) dla zwracanych dokumentów, bez ładowania całych encji
        var docIds = entities.Select(e => e.Id).ToList();
        var counts = await db2.DocumentEmbeddings.AsNoTracking()
            .Where(e => docIds.Contains(e.DocumentId))
            .GroupBy(e => e.DocumentId)
            .Select(g => new { DocumentId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var countMap = counts.ToDictionary(x => x.DocumentId, x => x.Count);

        var docs = entities.Select(MapToDocument).ToList();
        // Zapisz liczbę chunków w metadanych, żeby UI mógł ją odczytać bez dogrywania embeddingów
        foreach (var d in docs)
        {
            var c = countMap.GetValueOrDefault(d.Id, 0);
            d.Metadata["chunk_count"] = c;
        }

        return docs;
    }

    public async Task<bool> DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        // Usuń embeddingi (cascade powinno zadziałać, ale zachowujemy jawność i logi)
        var deletedEmb = await DeleteDocumentEmbeddingsAsync(documentId, cancellationToken);

        await using var db3 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var document = await db3.Documents.FindAsync(new object[] { documentId }, cancellationToken);
        if (document == null)
            return false;

        db3.Documents.Remove(document);
        var rowsAffected = await db3.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Usunięto dokument {DocumentId} (embeddingów: {Embeddings})", documentId, deletedEmb);
        return rowsAffected > 0;
    }

    public async Task<bool> UpdateDocumentAsync(Models.Document document, CancellationToken cancellationToken = default)
    {
        await using var db4 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var entity = await db4.Documents.FindAsync(new object[] { document.Id }, cancellationToken);

        if (entity == null)
            return false;

        entity.Title = document.Title;
        entity.Content = document.Content;
        entity.SourcePath = document.SourcePath;
        entity.FileType = document.FileType;
        entity.Metadata = JsonSerializer.Serialize(document.Metadata);
        entity.UpdatedAt = DateTime.UtcNow;

        var rowsAffected = await db4.SaveChangesAsync(cancellationToken);
        return rowsAffected > 0;
    }

    #endregion

    #region Embedding Operations

    public async Task<int> StoreEmbeddingsAsync(Guid documentId, List<TextChunk> chunks, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Zapisywanie {ChunkCount} embeddingów dla dokumentu {DocumentId}", 
            chunks.Count, documentId);

        var entities = chunks.Select(chunk => new DocumentEmbeddingEntity
        {
            TenantId = _tenantProvider.TenantId,
            DocumentId = documentId,
            ChunkIndex = chunk.ChunkIndex,
            Content = chunk.Content,
            Embedding = chunk.Embedding != null ? new Vector(NormalizeToStorageDimension(chunk.Embedding)) : null,
            EmbeddingDimension = Math.Min(chunk.Embedding?.Length ?? 0, StorageEmbeddingDimension),
            EmbeddingModel = chunk.EmbeddingModel ?? "unknown",
            CreatedAt = chunk.CreatedAt
        }).ToList();

        await using var db5 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        db5.DocumentEmbeddings.AddRange(entities);
        var saved = await db5.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Zapisano {SavedCount} embeddingów", saved);
        return saved;
    }

    public async Task<List<DocumentEmbeddingEntity>> GetDocumentEmbeddingsAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        await using var db6 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        return await db6.DocumentEmbeddings.AsNoTracking()
            .Where(e => e.DocumentId == documentId)
            .OrderBy(e => e.ChunkIndex)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<SimilaritySearchResult>> SearchSimilarAsync(
        float[] queryEmbedding, 
        double threshold = 0.7, 
        int maxResults = 10, 
        string? embeddingModel = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        
        try
        {
            // Ustaw ef_search lokalnie w transakcji, jeśli skonfigurowano
            // ef_search z konfiguracji (docelowo można rozbudować o wartości per-zapytanie)
            var efSearchToUse = _config?.PostgreSQL?.HnswEfSearch ?? 0;

            if (efSearchToUse > 0)
            {
                await using var db7 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
                var strategy = db7.Database.CreateExecutionStrategy();
                List<SimilaritySearchResult> resultsTx = new();
                await strategy.ExecuteAsync(async () =>
                {
                    await using var tx = await db7.Database.BeginTransactionAsync(cancellationToken);
                    await db7.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('hnsw.ef_search', CAST({efSearchToUse} AS text), true)", cancellationToken);
                    resultsTx = await db7.SearchSimilarAsync(NormalizeToStorageDimension(queryEmbedding), threshold, maxResults, embeddingModel);
                    await tx.CommitAsync(cancellationToken);
                });
                stopwatch.Stop();
                _logger.LogInformation("Similarity search (ef_search={Ef}) zwrócił {ResultCount} wyników w {ElapsedMs}ms", 
                    efSearchToUse, resultsTx.Count, stopwatch.ElapsedMilliseconds);
                return resultsTx;
            }

            await using var db8 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
            var results = await db8.SearchSimilarAsync(NormalizeToStorageDimension(queryEmbedding), threshold, maxResults, embeddingModel);
            
            stopwatch.Stop();
            _logger.LogInformation("Similarity search zwrócił {ResultCount} wyników w {ElapsedMs}ms", 
                results.Count, stopwatch.ElapsedMilliseconds);

            return results;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas wyszukiwania podobieństwa");
            throw;
        }
    }

    public async Task<List<SimilaritySearchResult>> SearchSimilarAsync(
        float[] queryEmbedding,
        double threshold,
        int maxResults,
        string? embeddingModel,
        int? efSearchOverride,
        CancellationToken cancellationToken = default)
    {
        // Jeśli przekazano ef_search override – użyj go zamiast wartości z konfiguracji
        var original = _config?.PostgreSQL?.HnswEfSearch ?? 0;
        var effectiveEf = efSearchOverride ?? original;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (effectiveEf > 0)
            {
                await using var db9 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
                var strategy = db9.Database.CreateExecutionStrategy();
                List<SimilaritySearchResult> resultsTx = new();
                await strategy.ExecuteAsync(async () =>
                {
                    await using var tx = await db9.Database.BeginTransactionAsync(cancellationToken);
                    await db9.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('hnsw.ef_search', CAST({effectiveEf} AS text), true)", cancellationToken);
                    resultsTx = await db9.SearchSimilarAsync(NormalizeToStorageDimension(queryEmbedding), threshold, maxResults, embeddingModel);
                    await tx.CommitAsync(cancellationToken);
                });
                stopwatch.Stop();
                _logger.LogInformation("Similarity search (ef_search={Ef}) zwrócił {ResultCount} wyników w {ElapsedMs}ms", effectiveEf, resultsTx.Count, stopwatch.ElapsedMilliseconds);
                return resultsTx;
            }

            await using var db10 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
            var results = await db10.SearchSimilarAsync(NormalizeToStorageDimension(queryEmbedding), threshold, maxResults, embeddingModel);
            stopwatch.Stop();
            _logger.LogInformation("Similarity search zwrócił {ResultCount} wyników w {ElapsedMs}ms", results.Count, stopwatch.ElapsedMilliseconds);
            return results;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas wyszukiwania podobieństwa (ef_override)");
            throw;
        }
    }

    public async Task<List<SimilaritySearchResult>> SearchSimilarForBotAsync(
        Guid botId,
        float[] queryEmbedding,
        double threshold = 0.7,
        int maxResults = 10,
        string? embeddingModel = null,
        CancellationToken cancellationToken = default)
    {
        var efSearchToUse = _config?.PostgreSQL?.HnswEfSearch ?? 0;
        var normalized = NormalizeToStorageDimension(queryEmbedding);
        var embeddingVector = new Vector(normalized);

        var query = @"
            SELECT 
                e.id AS ""Id"",
                e.document_id AS ""DocumentId"",
                e.chunk_index AS ""ChunkIndex"",
                e.content AS ""Content"",
                e.embedding_model AS ""EmbeddingModel"",
                d.title AS ""DocumentTitle"",
                d.created_at AS ""CreatedAt"",
                d.file_type AS ""DocumentType"",
                1 - (e.embedding <=> @embedding) AS ""SimilarityScore""
            FROM document_embeddings e
            INNER JOIN documents d ON e.document_id = d.id
            INNER JOIN bot_documents bd ON bd.document_id = e.document_id AND bd.tenant_id = e.tenant_id
            WHERE e.tenant_id = @tenant AND bd.bot_id = @bot AND 1 - (e.embedding <=> @embedding) >= @threshold";

        var parameters = new List<object>
        {
            new Npgsql.NpgsqlParameter("@embedding", embeddingVector),
            new Npgsql.NpgsqlParameter("@threshold", threshold),
            new Npgsql.NpgsqlParameter("@tenant", _tenantProvider.TenantId),
            new Npgsql.NpgsqlParameter("@bot", botId)
        };
        if (!string.IsNullOrEmpty(embeddingModel))
        {
            query += " AND e.embedding_model = @embeddingModel";
            parameters.Add(new Npgsql.NpgsqlParameter("@embeddingModel", embeddingModel));
        }
        query += " ORDER BY e.embedding <=> @embedding LIMIT @limit";
        parameters.Add(new Npgsql.NpgsqlParameter("@limit", maxResults));

        if (efSearchToUse > 0)
        {
            await using var db11 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
            var strategy = db11.Database.CreateExecutionStrategy();
            List<SimilaritySearchResult> resultsTx = new();
            await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await db11.Database.BeginTransactionAsync(cancellationToken);
                await db11.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('hnsw.ef_search', CAST({efSearchToUse} AS text), true)", cancellationToken);
                resultsTx = await db11.Database.SqlQueryRaw<SimilaritySearchResult>(query, parameters.ToArray()).ToListAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);
            });
            return resultsTx;
        }

        await using var db12 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        return await db12.Database.SqlQueryRaw<SimilaritySearchResult>(query, parameters.ToArray()).ToListAsync(cancellationToken);
    }

    public async Task<List<SimilaritySearchResult>> SearchSimilarForBotAsync(
        Guid botId,
        float[] queryEmbedding,
        double threshold,
        int maxResults,
        string? embeddingModel,
        int? efSearchOverride,
        CancellationToken cancellationToken = default)
    {
        var efSearchToUse = efSearchOverride ?? (_config?.PostgreSQL?.HnswEfSearch ?? 0);
        var normalized = NormalizeToStorageDimension(queryEmbedding);
        var embeddingVector = new Vector(normalized);

        var query = @"
            SELECT 
                e.id AS ""Id"",
                e.document_id AS ""DocumentId"",
                e.chunk_index AS ""ChunkIndex"",
                e.content AS ""Content"",
                e.embedding_model AS ""EmbeddingModel"",
                d.title AS ""DocumentTitle"",
                d.created_at AS ""CreatedAt"",
                d.file_type AS ""DocumentType"",
                1 - (e.embedding <=> @embedding) AS ""SimilarityScore""
            FROM document_embeddings e
            INNER JOIN documents d ON e.document_id = d.id
            INNER JOIN bot_documents bd ON bd.document_id = e.document_id AND bd.tenant_id = e.tenant_id
            WHERE e.tenant_id = @tenant AND bd.bot_id = @bot AND 1 - (e.embedding <=> @embedding) >= @threshold";

        var parameters = new List<object>
        {
            new Npgsql.NpgsqlParameter("@embedding", embeddingVector),
            new Npgsql.NpgsqlParameter("@threshold", threshold),
            new Npgsql.NpgsqlParameter("@tenant", _tenantProvider.TenantId),
            new Npgsql.NpgsqlParameter("@bot", botId)
        };
        if (!string.IsNullOrEmpty(embeddingModel))
        {
            query += " AND e.embedding_model = @embeddingModel";
            parameters.Add(new Npgsql.NpgsqlParameter("@embeddingModel", embeddingModel));
        }
        query += " ORDER BY e.embedding <=> @embedding LIMIT @limit";
        parameters.Add(new Npgsql.NpgsqlParameter("@limit", maxResults));

        if (efSearchToUse > 0)
        {
            await using var db13 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
            var strategy = db13.Database.CreateExecutionStrategy();
            List<SimilaritySearchResult> resultsTx = new();
            await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await db13.Database.BeginTransactionAsync(cancellationToken);
                await db13.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('hnsw.ef_search', CAST({efSearchToUse} AS text), true)", cancellationToken);
                resultsTx = await db13.Database.SqlQueryRaw<SimilaritySearchResult>(query, parameters.ToArray()).ToListAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);
            });
            return resultsTx;
        }

        await using var db14 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        return await db14.Database.SqlQueryRaw<SimilaritySearchResult>(query, parameters.ToArray()).ToListAsync(cancellationToken);
    }

    public async Task<int> DeleteDocumentEmbeddingsAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        await using var db15 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var embeddings = await db15.DocumentEmbeddings
            .Where(e => e.DocumentId == documentId)
            .ToListAsync(cancellationToken);

        db15.DocumentEmbeddings.RemoveRange(embeddings);
        var deleted = await db15.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Usunięto {DeletedCount} embeddingów dla dokumentu {DocumentId}", 
            deleted, documentId);

        return deleted;
    }

    public async Task<bool> DeleteChunkAsync(Guid embeddingId, CancellationToken cancellationToken = default)
    {
        await using var db16 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var emb = await db16.DocumentEmbeddings.FirstOrDefaultAsync(e => e.Id == embeddingId, cancellationToken);
        if (emb == null) return false;
        db16.DocumentEmbeddings.Remove(emb);
        var deleted = await db16.SaveChangesAsync(cancellationToken);
        return deleted > 0;
    }

    #endregion

    #region Statistics and Health

    public async Task<VectorStoreStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default)
    {
        await using var db17 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var totalDocuments = await db17.Documents.AsNoTracking().CountAsync(cancellationToken);
        var totalEmbeddings = await db17.DocumentEmbeddings.AsNoTracking().CountAsync(cancellationToken);

        var documentsByType = await db17.Documents.AsNoTracking()
            .GroupBy(d => d.FileType)
            .Select(g => new { FileType = g.Key ?? "Unknown", Count = g.Count() })
            .ToDictionaryAsync(x => x.FileType, x => x.Count, cancellationToken);

        var embeddingsByModel = await db17.DocumentEmbeddings.AsNoTracking()
            .GroupBy(e => e.EmbeddingModel)
            .Select(g => new { Model = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Model, x => x.Count, cancellationToken);

        var indexedVectors = await db17.DocumentEmbeddings.AsNoTracking()
            .Where(e => e.Embedding != null)
            .CountAsync(cancellationToken);

        return new VectorStoreStatistics
        {
            TotalDocuments = totalDocuments,
            TotalEmbeddings = totalEmbeddings,
            DocumentsByType = documentsByType,
            EmbeddingsByModel = embeddingsByModel,
            IndexedVectors = indexedVectors,
            LastUpdated = DateTime.UtcNow
        };
    }

    public async Task<DatabaseHealthStatus> GetHealthStatusAsync(CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var status = new DatabaseHealthStatus();

        try
        {
            // Test podstawowego połączenia
            await using var db18 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
            status.IsConnected = await db18.TestConnectionAsync();
            
            if (status.IsConnected)
            {
                // Sprawdź pgvector
                status.IsPgVectorAvailable = await db18.IsPgVectorAvailableAsync();

                // Pobierz wersje
                try
                {
                    var pgVersion = await db18.Database
                        .SqlQueryRaw<string>("SELECT version()")
                        .FirstOrDefaultAsync(cancellationToken);
                    
                    status.PostgreSQLVersion = pgVersion ?? "Unknown";

                    if (status.IsPgVectorAvailable)
                    {
                        var vectorVersion = await db18.Database
                            .SqlQueryRaw<string>("SELECT extversion FROM pg_extension WHERE extname = 'vector'")
                            .FirstOrDefaultAsync(cancellationToken);
                        
                        status.PgVectorVersion = vectorVersion ?? "Unknown";
                    }
                }
                catch (Exception ex)
                {
                    status.Issues.Add($"Nie można pobrać wersji: {ex.Message}");
                }
            }
            else
            {
                status.Issues.Add("Brak połączenia z bazą danych");
            }
        }
        catch (Exception ex)
        {
            status.IsConnected = false;
            status.Issues.Add($"Błąd połączenia: {ex.Message}");
        }

        stopwatch.Stop();
        status.ResponseTime = stopwatch.Elapsed;
        status.CheckedAt = DateTime.UtcNow;

        return status;
    }

    public async Task<List<Models.Document>> SearchDocumentsAsync(string query, int limit = 10, CancellationToken cancellationToken = default)
    {
        // PostgreSQL Full-Text Search (tsvector + ts_rank_cd) na tytule i treści
        // Używamy konfiguracji 'simple' (językowo neutralna); indeksy można dodać później
        var sql = @"
            SELECT 
                d.id AS ""Id"",
                d.title AS ""Title"",
                d.content AS ""Content"",
                d.source_path AS ""SourcePath"",
                d.file_type AS ""FileType"",
                d.metadata::text AS ""Metadata"",
                d.created_at AS ""CreatedAt"",
                d.updated_at AS ""UpdatedAt"",
                ts_rank_cd(
                    setweight(to_tsvector('simple', coalesce(d.title,'')), 'A') ||
                    setweight(to_tsvector('simple', coalesce(d.content,'')), 'B'),
                    plainto_tsquery('simple', @q)
                ) AS ""Rank""
            FROM documents d
            WHERE d.tenant_id = @tenant
              AND (
                setweight(to_tsvector('simple', coalesce(d.title,'')), 'A') ||
                setweight(to_tsvector('simple', coalesce(d.content,'')), 'B')
              ) @@ plainto_tsquery('simple', @q)
            ORDER BY ""Rank"" DESC, d.created_at DESC
            LIMIT @limit";

        await using var db19 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var rows = await db19.Database
            .SqlQueryRaw<FullTextDocRow>(sql,
                new Npgsql.NpgsqlParameter("@q", query),
                new Npgsql.NpgsqlParameter("@tenant", _tenantProvider.TenantId),
                new Npgsql.NpgsqlParameter("@limit", limit))
            .ToListAsync(cancellationToken);

        var results = new List<Models.Document>(rows.Count);
        foreach (var row in rows)
        {
            var metadata = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(row.Metadata))
            {
                try
                {
                    using var jsonDoc = JsonDocument.Parse(row.Metadata);
                    metadata = JsonSerializer.Deserialize<Dictionary<string, object>>(jsonDoc.RootElement) ?? new();
                }
                catch { /* ignore malformed metadata */ }
            }

            // Dołącz wynik full-text do metadanych dla późniejszej normalizacji w hybrydzie
            metadata["fulltext_rank"] = row.Rank;

            var doc = new Models.Document
            {
                Id = row.Id,
                Title = row.Title,
                Content = row.Content,
                SourcePath = row.SourcePath,
                FileType = row.FileType ?? string.Empty,
                Metadata = metadata,
                CreatedAt = row.CreatedAt,
                UpdatedAt = row.UpdatedAt
            };
            results.Add(doc);
        }

        return results;
    }

    #endregion

    #region Batch Operations

    public async Task<List<Guid>> StoreBatchDocumentsAsync(List<Models.Document> documents, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Rozpoczynanie batch zapisywania {DocumentCount} dokumentów", documents.Count);

        var entities = documents.Select(doc => new DocumentEntity
        {
            TenantId = _tenantProvider.TenantId,
            Id = doc.Id,
            Title = doc.Title,
            Content = doc.Content,
            SourcePath = doc.SourcePath,
            FileType = doc.FileType,
            Metadata = JsonSerializer.Serialize(doc.Metadata),
            CreatedAt = doc.CreatedAt,
            UpdatedAt = doc.UpdatedAt
        }).ToList();

        await using var db20 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        db20.Documents.AddRange(entities);
        await db20.SaveChangesAsync(cancellationToken);

        // Zapisz embeddingi batch
        var allEmbeddings = new List<DocumentEmbeddingEntity>();
        
        foreach (var doc in documents)
        {
            if (doc.Chunks.Any())
            {
                var embeddings = doc.Chunks.Select(chunk => new DocumentEmbeddingEntity
                {
                    TenantId = _tenantProvider.TenantId,
                    DocumentId = doc.Id,
                    ChunkIndex = chunk.ChunkIndex,
                    Content = chunk.Content,
                    Embedding = chunk.Embedding != null ? new Vector(NormalizeToStorageDimension(chunk.Embedding)) : null,
                    EmbeddingDimension = chunk.Embedding?.Length ?? 0,
                    EmbeddingModel = chunk.EmbeddingModel ?? "unknown",
                    CreatedAt = chunk.CreatedAt
                });
                
                allEmbeddings.AddRange(embeddings);
            }
        }

        if (allEmbeddings.Any())
        {
            db20.DocumentEmbeddings.AddRange(allEmbeddings);
            await db20.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation("Zapisano batch {DocumentCount} dokumentów z {EmbeddingCount} embeddingami", 
            documents.Count, allEmbeddings.Count);

        return entities.Select(e => e.Id).ToList();
    }

    public async Task<bool> RebuildVectorIndexesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogInformation("Rozpoczynanie przebudowy indeksów wektorowych");

            // Usuń istniejące indeksy
            await using var dbIdx = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
            await dbIdx.Database.ExecuteSqlRawAsync(
                "DROP INDEX IF EXISTS idx_document_embeddings_vector", cancellationToken);

            // Przebuduj indeks HNSW
            await dbIdx.Database.ExecuteSqlRawAsync(@"
                CREATE INDEX idx_document_embeddings_vector 
                ON document_embeddings USING hnsw (embedding vector_cosine_ops)
                WITH (m = 16, ef_construction = 64)", cancellationToken);

            _logger.LogInformation("Pomyślnie przebudowano indeksy wektorowe");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas przebudowy indeksów wektorowych");
            return false;
        }
    }

    #endregion

    #region Private Methods

    private static Models.Document MapToDocument(DocumentEntity entity)
    {
        var metadata = new Dictionary<string, object>();
        
        if (!string.IsNullOrEmpty(entity.Metadata))
        {
            try
            {
                using var jsonDoc = JsonDocument.Parse(entity.Metadata);
                metadata = JsonSerializer.Deserialize<Dictionary<string, object>>(jsonDoc.RootElement) ?? new();
            }
            catch
            {
                // Ignore JSON parsing errors
            }
        }

        // Odczytaj rozmiar pliku z metadanych jeśli dostępny
        long fileSizeBytes = 0;
        try
        {
            if (metadata.TryGetValue("fileSizeBytes", out var fs))
            {
                if (fs is JsonElement je)
                {
                    if (je.ValueKind == JsonValueKind.Number) fileSizeBytes = je.GetInt64();
                }
                else if (fs is long lfs) fileSizeBytes = lfs;
                else if (fs is int ifs) fileSizeBytes = ifs;
            }
            if (fileSizeBytes <= 0)
            {
                // fallback przybliżenie z długości treści
                fileSizeBytes = Math.Max(0, (entity.Content?.Length ?? 0));
            }
        }
        catch { }

        return new Models.Document
        {
            Id = entity.Id,
            Title = entity.Title,
            Content = entity.Content,
            SourcePath = entity.SourcePath,
            FileType = entity.FileType ?? "",
            Metadata = metadata,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
            FileSizeBytes = fileSizeBytes
        };
    }

    private static TextChunk MapToTextChunk(DocumentEmbeddingEntity entity)
    {
        return new TextChunk
        {
            Id = entity.Id,
            DocumentId = entity.DocumentId,
            ChunkIndex = entity.ChunkIndex,
            Content = entity.Content,
            Embedding = entity.Embedding != null
                ? TrimToOriginalDimension(entity.Embedding.ToArray(), entity.EmbeddingDimension)
                : null,
            EmbeddingModel = entity.EmbeddingModel,
            CreatedAt = entity.CreatedAt,
            StartPosition = entity.StartPosition,
            EndPosition = entity.EndPosition,
            Metadata = entity.ChunkMetadata
        };
    }

    private const int StorageEmbeddingDimension = 1536;

    private static float[] NormalizeToStorageDimension(float[] source)
    {
        if (source.Length == StorageEmbeddingDimension)
            return source;
        if (source.Length > StorageEmbeddingDimension)
            return source.Take(StorageEmbeddingDimension).ToArray();

        var padded = new float[StorageEmbeddingDimension];
        Array.Copy(source, padded, source.Length);
        return padded;
    }

    private static float[] TrimToOriginalDimension(float[] stored, int originalDimension)
    {
        if (originalDimension <= 0 || originalDimension > stored.Length)
            return stored;
        if (originalDimension == stored.Length)
            return stored;
        var trimmed = new float[originalDimension];
        Array.Copy(stored, trimmed, originalDimension);
        return trimmed;
    }

    #endregion

    // Typ pomocniczy do mapowania wyników FTS
    private sealed class FullTextDocRow
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string? SourcePath { get; set; }
        public string? FileType { get; set; }
        public string? Metadata { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public double Rank { get; set; }
    }
}
