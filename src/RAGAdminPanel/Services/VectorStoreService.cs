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

    public async Task<List<Models.Document>> GetDocumentsForGraphAsync(int take, CancellationToken cancellationToken = default)
    {
        if (take <= 0) return [];
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(ReadSnapshotAsync, cancellationToken);

        async Task<List<Models.Document>> ReadSnapshotAsync(CancellationToken ct)
        {
            // Read the document once and project only the persisted text and
            // source ranges for each chunk. Vectors stay in PostgreSQL.
            await using var snapshot = db.Database.IsNpgsql()
                ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct)
                : null;
            var rows = await db.Documents.AsNoTracking().AsSplitQuery()
                .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id)
                .Take(take)
                .Select(d => new
                {
                    Source = d,
                    Parts = d.Embeddings.OrderBy(p => p.ChunkIndex).ThenBy(p => p.Id)
                        .Select(p => new DocumentEmbeddingEntity
                        {
                            Id = p.Id, DocumentId = p.DocumentId, ChunkIndex = p.ChunkIndex,
                            Content = p.Content, StartPosition = p.StartPosition, EndPosition = p.EndPosition,
                            ChunkMetadataJson = p.ChunkMetadataJson, CreatedAt = p.CreatedAt,
                            EmbeddingModel = p.EmbeddingModel
                        }).ToList()
                }).ToListAsync(ct);
            if (snapshot is not null) await snapshot.CommitAsync(ct);

            return rows.Select(row =>
            {
                var document = MapToDocument(row.Source);
                document.Chunks = [.. row.Parts.Select(MapToTextChunk)];
                return document;
            }).ToList();
        }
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
        entity.UpdatedAt = NextVersion(entity.UpdatedAt);

        var rowsAffected = await db4.SaveChangesAsync(cancellationToken);
        document.UpdatedAt = entity.UpdatedAt;
        return rowsAffected > 0;
    }

    #endregion

    #region Embedding Operations

    public async Task<int> StoreEmbeddingsAsync(Guid documentId, List<TextChunk> chunks, CancellationToken cancellationToken = default)
    {
        if (chunks.Count == 0) return 0;
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var source = await db.Documents.AsNoTracking().Where(d => d.Id == documentId)
            .Select(d => d.Content).SingleOrDefaultAsync(cancellationToken);
        if (source is null) return 0;
        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            db.DocumentEmbeddings.Add(MapRow(db.TenantId, documentId, source, chunk));
        }
        return await db.SaveChangesAsync(cancellationToken);
    }

    private static DocumentEmbeddingEntity MapRow(Guid tenant, Guid documentId, string source, TextChunk chunk)
    {
        // Old imports sometimes lack coordinates. Never manufacture a match
        // using IndexOf: a sentence can occur more than once.
        var located = chunk.StartPosition >= 0 && chunk.EndPosition > chunk.StartPosition &&
            chunk.EndPosition <= source.Length &&
            source.AsSpan(chunk.StartPosition..chunk.EndPosition).SequenceEqual(chunk.Content);
        var vector = IndexedVector.Prepare(chunk.Embedding);
        return new DocumentEmbeddingEntity
        {
            Id = chunk.Id == Guid.Empty ? Guid.NewGuid() : chunk.Id,
            TenantId = tenant,
            DocumentId = documentId,
            ChunkIndex = chunk.ChunkIndex,
            Content = chunk.Content,
            StartPosition = located ? chunk.StartPosition : null,
            EndPosition = located ? chunk.EndPosition : null,
            ChunkMetadataJson = chunk.Metadata.Count == 0 ? null : JsonSerializer.Serialize(chunk.Metadata),
            Embedding = vector is null ? null : new Vector(vector),
            EmbeddingDimension = vector is null ? 0 : Math.Min(chunk.Embedding!.Length, StorageEmbeddingDimension),
            EmbeddingModel = chunk.EmbeddingModel ?? "unknown",
            CreatedAt = chunk.CreatedAt
        };
    }

    public async Task<bool> ReplaceDocumentIndexAsync(Models.Document document, CancellationToken cancellationToken = default)
    {
        await using var factoryContext = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var tenant = factoryContext.TenantId;
        var strategy = factoryContext.Database.CreateExecutionStrategy();
        var expected = document.UpdatedAt;
        var replacement = NextVersion(expected);
        var operation = Guid.NewGuid();
        var values = new Dictionary<string, object>(document.Metadata) { ["indexWriteId"] = operation };
        var metadata = JsonSerializer.Serialize(values);
        var saved = await strategy.ExecuteAsync(async ct =>
        {
            // Use a clean tracker on every retry. A failed insert must not erase the old index.
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            db.TenantId = tenant;
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // Use the version read before embedding work began, not the current
            // row after the expensive operation. The update locks that version.
            int updated = await db.Documents
                .Where(d => d.Id == document.Id && d.UpdatedAt == expected && d.Content == document.Content)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(d => d.UpdatedAt, replacement)
                    .SetProperty(d => d.Metadata, metadata), ct);
            if (updated != 1)
            {
                // A retry can follow a successful COMMIT whose reply never
                // arrived. The timestamp alone cannot identify our operation.
                var persisted = await db.Documents.AsNoTracking()
                    .Where(d => d.Id == document.Id && d.UpdatedAt == replacement)
                    .Select(d => d.Metadata).SingleOrDefaultAsync(ct);
                if (string.IsNullOrWhiteSpace(persisted)) return false;
                using var json = JsonDocument.Parse(persisted);
                return json.RootElement.ValueKind == JsonValueKind.Object &&
                    json.RootElement.TryGetProperty("indexWriteId", out var marker) &&
                    marker.ValueKind == JsonValueKind.String && marker.TryGetGuid(out var found) && found == operation;
            }
            await db.DocumentEmbeddings.Where(e => e.DocumentId == document.Id).ExecuteDeleteAsync(ct);
            foreach (var part in document.Chunks)
            {
                ct.ThrowIfCancellationRequested();
                db.DocumentEmbeddings.Add(MapRow(tenant, document.Id, document.Content, part));
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }, cancellationToken);
        if (saved)
        {
            document.UpdatedAt = replacement;
            document.Metadata["indexWriteId"] = operation;
        }
        return saved;
    }

    private static DateTime NextVersion(DateTime original)
    {
        // PostgreSQL timestamptz precision is one microsecond.
        var micros = Math.Max(DateTime.UtcNow.Ticks / 10, original.Ticks / 10 + 1);
        return new DateTime(checked(micros * 10), DateTimeKind.Utc);
    }

    public async Task<List<DocumentEmbeddingEntity>> GetDocumentEmbeddingsAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        await using var db6 = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        return await db6.DocumentEmbeddings.AsNoTracking()
            .Where(e => e.DocumentId == documentId)
            .OrderBy(e => e.ChunkIndex)
            .ToListAsync(cancellationToken);
    }

    public Task<List<SimilaritySearchResult>> SearchSimilarAsync(
        float[] queryEmbedding, double threshold = 0.7, int maxResults = 10,
        string? embeddingModel = null, CancellationToken cancellationToken = default) =>
        SearchSimilarAsync(queryEmbedding, threshold, maxResults, embeddingModel, null, cancellationToken);

    public Task<List<SimilaritySearchResult>> SearchSimilarAsync(
        float[] queryEmbedding, double threshold, int maxResults, string? embeddingModel,
        int? efSearchOverride, CancellationToken cancellationToken = default) =>
        SearchByOptionsAsync(queryEmbedding, new SearchOptions
        {
            SimilarityThreshold = threshold, MaxResults = maxResults, EmbeddingModel = embeddingModel
        }, efSearchOverride, cancellationToken);

    public Task<List<SimilaritySearchResult>> SearchSimilarForBotAsync(
        Guid botId, float[] queryEmbedding, double threshold = 0.7, int maxResults = 10,
        string? embeddingModel = null, CancellationToken cancellationToken = default) =>
        SearchSimilarForBotAsync(botId, queryEmbedding, threshold, maxResults, embeddingModel, null, cancellationToken);

    public Task<List<SimilaritySearchResult>> SearchSimilarForBotAsync(
        Guid botId, float[] queryEmbedding, double threshold, int maxResults, string? embeddingModel,
        int? efSearchOverride, CancellationToken cancellationToken = default) =>
        SearchByOptionsAsync(queryEmbedding, new SearchOptions
        {
            BotId = botId, SimilarityThreshold = threshold, MaxResults = maxResults, EmbeddingModel = embeddingModel
        }, efSearchOverride, cancellationToken);

    public async Task<List<SimilaritySearchResult>> SearchByOptionsAsync(
        float[] queryEmbedding, SearchOptions options, int? efSearchOverride, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (options.MaxResults <= 0 || !double.IsFinite(options.SimilarityThreshold) ||
            IndexedVector.Prepare(queryEmbedding) is not { } normalized) return [];
        var configured = efSearchOverride ?? _config.PostgreSQL.HnswEfSearch;
        var ef = Math.Clamp(Math.Max(configured > 0 ? configured : 40, options.MaxResults), 1, 1000);
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlAsync(
                $"SELECT set_config('hnsw.ef_search', CAST({ef} AS text), true), set_config('hnsw.iterative_scan', 'strict_order', true)", ct);
            var results = await db.SearchSimilarAsync(normalized, options, ct);
            await tx.CommitAsync(ct);
            return results;
        }, cancellationToken);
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

    public Task<List<Models.Document>> SearchDocumentsAsync(
        string query, int limit = 10, CancellationToken cancellationToken = default) =>
        SearchDocumentsAsync(query, new SearchOptions { MaxResults = limit }, cancellationToken);

    public async Task<List<Models.Document>> SearchDocumentsAsync(
        string query, SearchOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (options.MaxResults <= 0 || string.IsNullOrWhiteSpace(query)) return [];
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
            WHERE (
                setweight(to_tsvector('simple', coalesce(d.title,'')), 'A') ||
                setweight(to_tsvector('simple', coalesce(d.content,'')), 'B')
              ) @@ plainto_tsquery('simple', @q)
            ";

        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        List<object> parameters =
        [
            new Npgsql.NpgsqlParameter("q", query),
            new Npgsql.NpgsqlParameter("limit", options.MaxResults)
        ];
        sql += " AND " + DocumentScope.Where(db.TenantId, options, parameters);
        if (!string.IsNullOrWhiteSpace(options.EmbeddingModel))
        {
            sql += """
                 AND EXISTS (
                    SELECT 1 FROM document_embeddings e
                    WHERE e.tenant_id = d.tenant_id AND e.document_id = d.id AND e.embedding_model = @model
                 )
                """;
            parameters.Add(new Npgsql.NpgsqlParameter("model", options.EmbeddingModel));
        }
        sql += " ORDER BY \"Rank\" DESC, d.created_at DESC, d.id LIMIT @limit";
        var rows = await db.Database.SqlQueryRaw<FullTextDocRow>(sql, [.. parameters]).ToListAsync(cancellationToken);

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
        if (documents.Count == 0) return [];
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        foreach (var document in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var metadata = new Dictionary<string, object>(document.Metadata) { ["fileSizeBytes"] = document.FileSizeBytes };
            var entity = new DocumentEntity
            {
                TenantId = db.TenantId,
                Id = document.Id,
                Title = document.Title,
                Content = document.Content,
                SourcePath = document.SourcePath,
                FileType = document.FileType,
                Metadata = JsonSerializer.Serialize(metadata),
                CreatedAt = document.CreatedAt,
                UpdatedAt = document.UpdatedAt
            };
            foreach (var chunk in document.Chunks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                entity.Embeddings.Add(MapRow(db.TenantId, entity.Id, entity.Content, chunk));
            }
            db.Documents.Add(entity);
        }

        // One EF transaction covers the documents and their complete set of rows.
        await db.SaveChangesAsync(cancellationToken);
        return [.. documents.Select(document => document.Id)];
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
            Content = entity.Content ?? string.Empty,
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
            StartPosition = entity.StartPosition ?? 0,
            EndPosition = entity.EndPosition ?? 0,
            Metadata = entity.ChunkMetadataJson is null ? [] :
                JsonSerializer.Deserialize<Dictionary<string, object>>(entity.ChunkMetadataJson) ?? []
        };
    }

    private const int StorageEmbeddingDimension = IndexedVector.Dimension;

    private static float[] NormalizeToStorageDimension(float[] source) => IndexedVector.Normalize(source);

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
