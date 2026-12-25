using RAGAdminPanel.Data;
using RAGAdminPanel.Models;
using RAGAdminPanel.Fragments;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace RAGAdminPanel.Services;

/// <summary>
/// Implementacja zaawansowanego semantic search z rerankingiem
/// </summary>
public class SemanticSearchService : ISemanticSearchService
{
    private readonly IVectorStoreService _vectorStore;
    private readonly IEmbeddingService _embeddingService;
    private readonly IEmbeddingServiceResolver? _embeddingResolver;
    private readonly ISettingsService? _settingsService;
    private readonly IDbContextFactory<RAGDbContext> _dbFactory;
    private readonly ILogger<SemanticSearchService> _logger;
    private readonly ILLMService? _llmService;
    private readonly ILLMRerankerService? _llmReranker;
    private readonly ICohereRerankService? _cohereReranker;
    private readonly ITenantProvider _tenantProvider;

    public SemanticSearchService(
        IVectorStoreService vectorStore,
        IEmbeddingService embeddingService,
        IDbContextFactory<RAGDbContext> dbContextFactory,
        ILogger<SemanticSearchService> logger,
        ILLMService? llmService,
        ILLMRerankerService? llmReranker = null,
        ICohereRerankService? cohereReranker = null,
        IEmbeddingServiceResolver? embeddingResolver = null,
        ISettingsService? settingsService = null,
        ITenantProvider? tenantProvider = null)
    {
        _vectorStore = vectorStore;
        _embeddingService = embeddingService;
        _dbFactory = dbContextFactory;
        _logger = logger;
        _llmService = llmService;
        _llmReranker = llmReranker;
        _cohereReranker = cohereReranker;
        _embeddingResolver = embeddingResolver;
        _settingsService = settingsService;
        _tenantProvider = tenantProvider ?? new TenantProvider();
    }

    private async Task<string> EffectiveQueryAsync(string query, SearchOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!options.RewriteQuery || _llmService is null || string.IsNullOrWhiteSpace(query)) return query;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(400));
            var suggestion = await _llmService.AnalyzeAndImproveQueryAsync(query, timeout.Token);
            if (!string.IsNullOrWhiteSpace(suggestion?.ImprovedQuery)) return suggestion.ImprovedQuery.Trim();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug("Użyto pierwotnego zapytania ({Kind}).", ex.GetType().Name);
        }
        ct.ThrowIfCancellationRequested();
        return query;
    }

    public async Task<SemanticSearchResult> SearchAsync(
        string query, SearchOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new SearchOptions();
        if (options.MaxResults <= 0 || string.IsNullOrWhiteSpace(query))
            return new() { Query = query, Options = options };
        string effective = await EffectiveQueryAsync(query, options, cancellationToken);
        return await SearchCoreAsync(query, effective, options, cancellationToken);
    }

    private async Task<SemanticSearchResult> SearchCoreAsync(
        string query, string effectiveQuery, SearchOptions options, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = new SemanticSearchResult
            {
                Query = effectiveQuery,
                Options = options,
                Metadata = new SearchMetadata { SearchStrategy = "Semantic" }
            };
            if (options.EnableVerboseLogging)
            {
                _logger.LogInformation("[RAG.Verbose] Semantic: query=''{Query}'' eff=''{Eff}'' threshold={Thr} maxResults={Max}",
                    query, effectiveQuery, options.SimilarityThreshold, options.MaxResults);
            }

            // 1. Generuj embedding dla zapytania
            var embeddingStopwatch = Stopwatch.StartNew();
            // Wybór providera embeddu do zapytania na podstawie preferencji tenant
            IEmbeddingService embProvider = _embeddingService;
            if (_settingsService != null && _embeddingResolver != null)
            {
                var prefs = await _settingsService.GetEmbeddingPreferencesAsync(cancellationToken: cancellationToken);
                embProvider = await _embeddingResolver.GetAsync(prefs.Provider, cancellationToken);
            }
            var queryEmbedding = await embProvider.GenerateEmbeddingAsync(effectiveQuery, cancellationToken);
            embeddingStopwatch.Stop();
            result.Metadata.EmbeddingTime = embeddingStopwatch.Elapsed;
            result.Metadata.UsedEmbeddingModel = embProvider.GetProviderInfo().ModelName;
            if (options.EnableVerboseLogging)
            {
                _logger.LogInformation("[RAG.Verbose] Embedding: model={Model} timeMs={Ms}", result.Metadata.UsedEmbeddingModel, embeddingStopwatch.ElapsedMilliseconds);
            }

            // 2. Wyszukaj podobne embeddingi
            var searchStopwatch = Stopwatch.StartNew();
            if (!queryEmbedding.HasValue)
            {
                throw new InvalidOperationException("Nie udało się wygenerować embeddingu dla zapytania");
            }
            var searchResults = await SearchByEmbeddingAsync(queryEmbedding.Value.Span.ToArray(), options, cancellationToken);
            searchStopwatch.Stop();
            result.Metadata.DatabaseTime = searchStopwatch.Elapsed;
            if (options.EnableVerboseLogging)
            {
                _logger.LogInformation("[RAG.Verbose] VectorSearch: found={Found} timeMs={Ms}", searchResults.Results.Count, searchStopwatch.ElapsedMilliseconds);
            }

            // 3. Kopiuj wyniki
            result.Results = searchResults.Results;
            result.TotalFound = searchResults.TotalFound;

            // 4. Dodaj highlights
            if (!options.OnePassagePerDocument)
                await AddHighlightsToResults(result.Results, query, cancellationToken);

            // 5. Reranking jeśli włączony
            if (options.UseReranking)
            {
                var rerankStopwatch = Stopwatch.StartNew();
                result.Results = await RerankResultsAsync(result.Results, query, options.RerankingStrategy, cancellationToken);
                rerankStopwatch.Stop();
                result.Metadata.RerankingTime = rerankStopwatch.Elapsed;
                if (options.EnableVerboseLogging)
                {
                    _logger.LogInformation("[RAG.Verbose] Rerank: strategy={Strategy} timeMs={Ms} afterCount={Count}", options.RerankingStrategy, rerankStopwatch.ElapsedMilliseconds, result.Results.Count);
                }
            }

            // 6. Generuj sugerowane zapytania
            if (!options.OnePassagePerDocument)
                result.SuggestedQueries = await GenerateSuggestedQueries(query, result.Results, cancellationToken);

            stopwatch.Stop();
            result.SearchTime = stopwatch.Elapsed;

            _logger.LogInformation("Semantic search ukończony w {ElapsedMs}ms, znaleziono {ResultCount} wyników",
                stopwatch.ElapsedMilliseconds, result.Results.Count);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas semantic search dla zapytania: '{Query}'", query);
            throw;
        }
    }

    public async Task<SemanticSearchResult> SearchByEmbeddingAsync(float[] queryEmbedding, SearchOptions? options = null, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        options ??= new SearchOptions();

        var result = new SemanticSearchResult
        {
            Options = options,
            Metadata = new SearchMetadata { SearchStrategy = "EmbeddingVector" }
        };

        try
        {
            int? efOverride = null;
            if (options.MetadataFilters.TryGetValue("ef_search_override", out var value) &&
                int.TryParse(value?.ToString(), out var ef)) efOverride = ef;

            var searchResults = await _vectorStore.SearchByOptionsAsync(
                queryEmbedding, options, efOverride, cancellationToken);
            result.TotalFound = searchResults.Count;

            var items = searchResults.Select(SearchResultItem.FromVector).ToList();
            if (options.IncludeContext && items.Count > 0)
                await AddContextAsync(items, options.ContextChunks, cancellationToken);
            result.Results = items;
            stopwatch.Stop();
            result.SearchTime = stopwatch.Elapsed;

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas wyszukiwania po embeddingu");
            throw;
        }
    }

    public async Task<SemanticSearchResult> HybridSearchAsync(string query, SearchOptions? options = null, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        options ??= new SearchOptions();

        _logger.LogInformation("Rozpoczynanie hybrid search dla zapytania: '{Query}'", query);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (options.MaxResults <= 0 || string.IsNullOrWhiteSpace(query))
                return new() { Query = query, Options = options };

            // Resolve one query and one document scope for both result lists.
            var rewrittenQuery = await EffectiveQueryAsync(query, options, cancellationToken);
            var semanticTask = SearchCoreAsync(query, rewrittenQuery, options.ForHybridRanking(), cancellationToken);
            var fulltextTask = _vectorStore.SearchDocumentsAsync(rewrittenQuery, options, cancellationToken);
            await Task.WhenAll(semanticTask, fulltextTask);
            var semanticResults = await semanticTask;
            var fulltextResults = await fulltextTask;

            var combinedResults = HybridRanking.Combine(
                semanticResults.Results, fulltextResults, options, rewrittenQuery, DateTime.UtcNow);
            if (options.EnableVerboseLogging)
            {
                // Log: normalizacja FTS (min/max), top-5 połączonych wyników, ich komponenty
                var ftRanks = fulltextResults
                    .Select(d => d.Metadata != null && d.Metadata.TryGetValue("fulltext_rank", out var rObj) ? (rObj is double dd ? dd : rObj is float ff ? (double)ff : 0.0) : 0.0)
                    .ToList();
                var min = ftRanks.Count>0? ftRanks.Min():0.0; var max = ftRanks.Count>0? ftRanks.Max():0.0;
                _logger.LogInformation("[RAG.Verbose] Hybrid: FT min={Min:F4} max={Max:F4} semWeight={W} fusion={Fusion}", min, max, options.SemanticWeight, options.FusionStrategy);
                foreach (var (it, idx) in combinedResults.Take(5).Select((x,i)=>(x,i)))
                {
                    var ftScore = it.Metadata != null && it.Metadata.TryGetValue("fulltext_norm", out var n) && n is double d ? d : 0.0;
                    _logger.LogInformation("[RAG.Verbose] HybridTop{Idx}: Doc='{Title}', Score={Score:F3}, SemSim={Sim:F3}, FTS={FT:F3}, Type={Type}",
                        idx+1, it.DocumentTitle, it.RerankScore ?? it.SimilarityScore, it.SimilarityScore, ftScore, it.MatchInfo.MatchType);
                }
            }

            var result = new SemanticSearchResult
            {
                Query = query,
                Results = combinedResults,
                Options = options,
                TotalFound = semanticResults.Results.Select(item => item.DocumentId)
                    .Union(fulltextResults.Select(doc => doc.Id)).Count(),
                Metadata = new SearchMetadata
                {
                    SearchStrategy = "Hybrid",
                    UsedEmbeddingModel = semanticResults.Metadata.UsedEmbeddingModel
                }
            };

            if (options.IncludeContext) await AddContextAsync(result.Results, options.ContextChunks, cancellationToken);
            await AddHighlightsToResults(result.Results, query, cancellationToken);
            result.SuggestedQueries = await GenerateSuggestedQueries(query, result.Results, cancellationToken);

            // Uzupełnij metryki hybrydy (po utworzeniu result)
            var ftRanksRaw = fulltextResults
                .Select(d => d.Metadata != null && d.Metadata.TryGetValue("fulltext_rank", out var rObj)
                    ? (rObj is double dd ? dd : rObj is float ff ? (double)ff : rObj is JsonElement je && je.ValueKind == JsonValueKind.Number && je.TryGetDouble(out var jd) ? jd : 0.0)
                    : 0.0)
                .ToList();
            result.Metadata.FullTextRankMin = ftRanksRaw.Count > 0 ? ftRanksRaw.Min() : 0.0;
            result.Metadata.FullTextRankMax = ftRanksRaw.Count > 0 ? ftRanksRaw.Max() : 0.0;
            result.Metadata.SemanticWeightUsed = options.SemanticWeight;
            result.Metadata.FusionStrategyUsed = options.FusionStrategy.ToString();
            result.Metadata.RrfKUsed = options.RrfK;

            stopwatch.Stop();
            result.SearchTime = stopwatch.Elapsed;

            _logger.LogInformation("Hybrid search ukończony w {ElapsedMs}ms", stopwatch.ElapsedMilliseconds);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas hybrid search dla zapytania: '{Query}'", query);
            throw;
        }
    }

    public async Task<SemanticSearchResult> FindSimilarDocumentsAsync(Guid documentId, SearchOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new SearchOptions();

        // Pobierz embeddingi dokumentu
        var documentEmbeddings = await _vectorStore.GetDocumentEmbeddingsAsync(documentId, cancellationToken);

        if (!documentEmbeddings.Any())
        {
            return new SemanticSearchResult { Query = $"Similar to document: {documentId}" };
        }

        // Użyj pierwszego embeddingu jako reprezentatywnego
        var firstEmbedding = documentEmbeddings.First();
        if (firstEmbedding.Embedding == null)
        {
            return new SemanticSearchResult { Query = $"Similar to document: {documentId}" };
        }

        var queryEmbedding = firstEmbedding.Embedding.ToArray();

        var result = await SearchByEmbeddingAsync(queryEmbedding, options, cancellationToken);

        // Usuń oryginalny dokument z wyników
        result.Results = result.Results.Where(r => r.DocumentId != documentId).ToList();
        result.Query = $"Similar to document: {documentId}";

        return result;
    }

    public async Task<List<SearchResultItem>> RerankResultsAsync(
        List<SearchResultItem> originalResults,
        string query,
        RerankingStrategy rerankingStrategy = RerankingStrategy.Semantic,
        CancellationToken cancellationToken = default)
    {
        if (!originalResults.Any() || rerankingStrategy == RerankingStrategy.None)
            return originalResults;

        _logger.LogDebug("Rerankowanie {ResultCount} wyników używając strategii {Strategy}",
            originalResults.Count, rerankingStrategy);

        try
        {
            switch (rerankingStrategy)
            {
                case RerankingStrategy.Semantic:
                    return await SemanticRerank(originalResults, query, cancellationToken);

                case RerankingStrategy.Popularity:
                    return PopularityRerank(originalResults);

                case RerankingStrategy.Recency:
                    return RecencyRerank(originalResults);

                case RerankingStrategy.Combined:
                    return await CombinedRerank(originalResults, query, cancellationToken);

                case RerankingStrategy.LLM:
                    return await LLMRerank(originalResults, query, cancellationToken);

                case RerankingStrategy.Cohere:
                    return await CohereRerank(originalResults, query, cancellationToken);

                default:
                    return originalResults;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas rerankingu, zwracanie oryginalnych wyników");
            return originalResults;
        }
    }

    public async Task<List<string>> GetQuerySuggestionsAsync(string partialQuery, int maxSuggestions = 5, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(partialQuery) || partialQuery.Length < 3)
            return new List<string>();

        try
        {
            // Przeszukaj w tytułach dokumentów i content fragmentach
            await using var dbA = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
            var suggestions = await dbA.Documents
                .Where(d => d.Title.Contains(partialQuery) || d.Content.Contains(partialQuery))
                .SelectMany(d => new[] { d.Title })
                .Where(title => title.Contains(partialQuery, StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .Take(maxSuggestions)
                .ToListAsync(cancellationToken);

            return suggestions;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas generowania sugestii zapytań");
            return new List<string>();
        }
    }

    public async Task<QueryAnalysis> AnalyzeQueryAsync(string query, CancellationToken cancellationToken = default)
    {
        var analysis = new QueryAnalysis
        {
            OriginalQuery = query,
            Keywords = ExtractKeywords(query),
            Intents = AnalyzeIntents(query),
            Complexity = DetermineComplexity(query),
            ExpectedResultCount = await EstimateResultCount(query, cancellationToken)
        };

        analysis.SuggestedRephrasings = GenerateRephrasings(query, analysis.Keywords);

        return analysis;
    }

    #region Private Methods

    private sealed class Neighbor
    {
        public int Position { get; set; }
        public string Content { get; set; } = "";
        public int? StartPosition { get; set; }
        public int? EndPosition { get; set; }
    }

    private async Task AddContextAsync(List<SearchResultItem> items, int contextChunks, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        foreach (var item in items) item.ExtendedContext = item.Content;
        if (contextChunks <= 0) return;
        var matches = items.Where(item => item.MatchInfo.MatchType != MatchType.Keyword).ToArray();
        if (matches.Length == 0) return;

        // Pair each hit with its own index, document and model. A cartesian
        // product of document ids and indices can read unrelated paragraphs.
        const string query = """
            SELECT DISTINCT ON (requested.pos, neighbor.chunk_index)
                   requested.pos::int AS "Position",
                   neighbor.source_start AS "StartPosition", neighbor.source_end AS "EndPosition",
                   neighbor.content AS "Content"
            FROM unnest(@ids::uuid[]) WITH ORDINALITY AS requested(id, pos)
            JOIN document_embeddings hit ON hit.id = requested.id AND hit.tenant_id = @tenant
            JOIN document_embeddings neighbor
              ON neighbor.tenant_id = hit.tenant_id AND neighbor.document_id = hit.document_id
             AND neighbor.embedding_model = hit.embedding_model
             AND neighbor.chunk_index BETWEEN hit.chunk_index::bigint - @radius AND hit.chunk_index::bigint + @radius
             AND (neighbor.chunk_index <> hit.chunk_index OR neighbor.id = hit.id)
            ORDER BY requested.pos, neighbor.chunk_index, neighbor.created_at DESC, neighbor.id
            """;
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, ct);
        var rows = await db.Database.SqlQueryRaw<Neighbor>(query,
            new Npgsql.NpgsqlParameter("tenant", db.TenantId),
            new Npgsql.NpgsqlParameter("ids", matches.Select(hit => hit.Id).ToArray()),
            new Npgsql.NpgsqlParameter("radius", contextChunks)).ToListAsync(ct);
        foreach (var group in rows.GroupBy(row => row.Position))
        {
            ct.ThrowIfCancellationRequested();
            matches[group.Key - 1].ExtendedContext = PassageContext.Join(
                group.Select(row => (row.StartPosition, row.EndPosition, row.Content)));
        }
    }

    private async Task AddHighlightsToResults(List<SearchResultItem> results, string query, CancellationToken cancellationToken)
    {
        var keywords = ExtractKeywords(query);

        foreach (var result in results)
        {
            result.Highlights = GenerateHighlights(result.Content, keywords);
        }
    }

    private List<string> GenerateHighlights(string content, List<string> keywords)
    {
        var highlights = new List<string>();

        foreach (var keyword in keywords.Take(3)) // Maksymalnie 3 highlights
        {
            var regex = new Regex($@"\b\w*{Regex.Escape(keyword)}\w*\b", RegexOptions.IgnoreCase);
            var matches = regex.Matches(content);

            foreach (Match match in matches.Take(2)) // Maksymalnie 2 match per keyword
            {
                var excerpt = SourceExcerpt.At(content, match.Index, 100);
                var start = excerpt.Start;
                var length = excerpt.End - excerpt.Start;
                var highlight = content[excerpt.Range];

                if (start > 0) highlight = "..." + highlight;
                if (start + length < content.Length) highlight = highlight + "...";

                highlights.Add(highlight);
            }
        }

        return highlights.Distinct().ToList();
    }

    private async Task<List<string>> GenerateSuggestedQueries(string originalQuery, List<SearchResultItem> results, CancellationToken cancellationToken)
    {
        var suggestions = new List<string>();

        // Na podstawie znalezionych dokumentów
        var documentTitles = results.Take(3).Select(r => r.DocumentTitle).ToList();
        foreach (var title in documentTitles)
        {
            var words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2)
            {
                suggestions.Add(string.Join(" ", words.Take(3)));
            }
        }

        // Dodaj variations oryginalnego zapytania
        var keywords = ExtractKeywords(originalQuery);
        if (keywords.Count >= 2)
        {
            suggestions.Add(string.Join(" AND ", keywords.Take(2)));
            suggestions.Add($"jak {originalQuery}");
            suggestions.Add($"{originalQuery} tutorial");
        }

        return suggestions.Distinct().Take(5).ToList();
    }

    private List<string> ExtractKeywords(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return new List<string>();

        // Prosta ekstrakcja słów kluczowych
        var words = query.ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 2)
            .Where(w => !IsStopWord(w))
            .Distinct()
            .ToList();

        return words;
    }

    private bool IsStopWord(string word)
    {
        var stopWords = new HashSet<string> { "the", "and", "or", "but", "in", "on", "at", "to", "for", "of", "with", "by", "i", "jak", "co", "to", "w", "na", "z", "do", "się", "że", "jest", "a", "o" };
        return stopWords.Contains(word.ToLowerInvariant());
    }

    private List<QueryIntent> AnalyzeIntents(string query)
    {
        var intents = new List<QueryIntent>();
        var lowerQuery = query.ToLowerInvariant();

        if (lowerQuery.Contains("jak") || lowerQuery.Contains("how")) intents.Add(QueryIntent.HowTo);
        if (lowerQuery.Contains("co to") || lowerQuery.Contains("what is")) intents.Add(QueryIntent.Definition);
        if (lowerQuery.Contains("?")) intents.Add(QueryIntent.Question);
        if (lowerQuery.Contains("vs") || lowerQuery.Contains("versus")) intents.Add(QueryIntent.Comparison);

        if (!intents.Any()) intents.Add(QueryIntent.Search);

        return intents;
    }

    private QueryComplexity DetermineComplexity(string query)
    {
        var wordCount = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

        return wordCount switch
        {
            <= 3 => QueryComplexity.Simple,
            <= 7 => QueryComplexity.Medium,
            <= 15 => QueryComplexity.Complex,
            _ => QueryComplexity.VeryComplex
        };
    }

    private async Task<int> EstimateResultCount(string query, CancellationToken cancellationToken)
    {
        try
        {
            var keywords = ExtractKeywords(query);
            if (!keywords.Any()) return 0;

            await using var dbC = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
            var estimatedCount = await dbC.Documents
                .Where(d => keywords.Any(k => d.Content.Contains(k)))
                .CountAsync(cancellationToken);

            return Math.Min(estimatedCount * 3, 100); // Przybliżona liczba chunków
        }
        catch
        {
            return 10; // Fallback
        }
    }

    private List<string> GenerateRephrasings(string query, List<string> keywords)
    {
        var rephrasings = new List<string>();

        if (keywords.Count >= 2)
        {
            rephrasings.Add(string.Join(" ", keywords));
            rephrasings.Add(string.Join(" OR ", keywords));

            if (keywords.Count >= 3)
            {
                rephrasings.Add(string.Join(" ", keywords.Take(2)) + " przykład");
            }
        }

        return rephrasings.Take(3).ToList();
    }

    #endregion

    #region Reranking Methods

    /// <summary>
    /// Semantic reranking - ponowna ocena na podstawie podobieństwa
    /// </summary>
    private async Task<List<SearchResultItem>> SemanticRerank(
        List<SearchResultItem> results,
        string query,
        CancellationToken cancellationToken)
    {
        try
        {
            // Dla semantic reranking po prostu sortujemy według similarity score
            return results.OrderByDescending(r => r.SimilarityScore).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas semantic rerank");
            return results;
        }
    }

    /// <summary>
    /// Popularity reranking - na podstawie popularności dokumentów
    /// </summary>
    private List<SearchResultItem> PopularityRerank(List<SearchResultItem> results)
    {
        try
        {
            // Symulacja popularności na podstawie wieku dokumentu (nowsze = popularne)
            return results.OrderByDescending(r => r.CreatedAt)
                         .ThenByDescending(r => r.SimilarityScore)
                         .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas popularity rerank");
            return results;
        }
    }

    /// <summary>
    /// Recency reranking - na podstawie daty utworzenia
    /// </summary>
    private List<SearchResultItem> RecencyRerank(List<SearchResultItem> results)
    {
        try
        {
            return results.OrderByDescending(r => r.CreatedAt)
                         .ThenByDescending(r => r.SimilarityScore)
                         .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas recency rerank");
            return results;
        }
    }

    /// <summary>
    /// Combined reranking - kombinacja różnych czynników
    /// </summary>
    private async Task<List<SearchResultItem>> CombinedRerank(
        List<SearchResultItem> results,
        string query,
        CancellationToken cancellationToken)
    {
        try
        {
            // Kombinacja: 60% similarity, 30% recency, 10% popularity
            var now = DateTime.UtcNow;

            foreach (var result in results)
            {
                var daysSinceCreation = (now - result.CreatedAt).TotalDays;
                var recencyScore = Math.Max(0, 1.0 - (daysSinceCreation / 365)); // Score spada przez rok
                var popularityScore = Math.Min(1.0, daysSinceCreation / 30); // Popularity rośnie przez miesiąc

                result.RerankScore =
                    (0.6 * result.SimilarityScore) +
                    (0.3 * recencyScore) +
                    (0.1 * popularityScore);
            }

            return results.OrderByDescending(r => r.RerankScore ?? r.SimilarityScore).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas combined rerank");
            return results;
        }
    }

    /// <summary>
    /// LLM-based reranking używający OpenAI/Claude/Gemini/Grok
    /// </summary>
    private async Task<List<SearchResultItem>> LLMRerank(
        List<SearchResultItem> results,
        string query,
        CancellationToken cancellationToken)
    {
        if (_llmReranker == null)
        {
            _logger.LogWarning("LLM reranker nie jest dostępny, używanie semantic rerank");
            return await SemanticRerank(results, query, cancellationToken);
        }

        try
        {
            _logger.LogDebug("Używanie LLM reranker dla {Count} wyników", results.Count);

            // Konwertuj SearchResultItem na SemanticSearchChunk dla LLM reranker
            var chunks = results.Select(r => new SemanticSearchChunk
            {
                Id = r.Id,
                DocumentId = r.DocumentId,
                Content = r.Content,
                Similarity = r.SimilarityScore,
                ChunkIndex = r.ChunkIndex,
                EmbeddingModel = r.EmbeddingModel,
                CreatedAt = r.CreatedAt
            }).ToList();

            var rerankedChunks = await _llmReranker.RerankAsync(query, chunks, cancellationToken: cancellationToken);

            // Konwertuj z powrotem na SearchResultItem i ustaw RerankScore
            var rerankedResults = new List<SearchResultItem>();
            for (int i = 0; i < rerankedChunks.Count; i++)
            {
                var chunk = rerankedChunks[i];
                var originalResult = results.First(r => r.Id == chunk.Id);

                originalResult.RerankScore = chunk.LLMRelevanceScore ?? originalResult.SimilarityScore;
                originalResult.Metadata["LLMReasoning"] = chunk.LLMReasoning ?? "";

                rerankedResults.Add(originalResult);
            }

            // Odrzuć niską trafność (domyślny próg)
            const double threshold = 0.30;
            rerankedResults = rerankedResults
                .Where(r => (r.RerankScore ?? r.SimilarityScore) >= threshold)
                .OrderByDescending(r => r.RerankScore ?? r.SimilarityScore)
                .ToList();

            _logger.LogDebug("LLM reranking ukończony, {Count} wyników po filtracji", rerankedResults.Count);
            return rerankedResults;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas LLM rerank, używanie fallback");
            return await SemanticRerank(results, query, cancellationToken);
        }
    }

    /// <summary>
    /// Cohere Rerank API reranking
    /// </summary>
    private async Task<List<SearchResultItem>> CohereRerank(
        List<SearchResultItem> results,
        string query,
        CancellationToken cancellationToken)
    {
        if (_cohereReranker == null)
        {
            _logger.LogWarning("Cohere reranker nie jest dostępny, używanie semantic rerank");
            return await SemanticRerank(results, query, cancellationToken);
        }

        try
        {
            _logger.LogDebug("Używanie Cohere reranker dla {Count} wyników", results.Count);

            // Konwertuj SearchResultItem na SemanticSearchChunk dla Cohere reranker
            var chunks = results.Select(r => new SemanticSearchChunk
            {
                Id = r.Id,
                DocumentId = r.DocumentId,
                Content = r.Content,
                Similarity = r.SimilarityScore,
                ChunkIndex = r.ChunkIndex,
                EmbeddingModel = r.EmbeddingModel,
                CreatedAt = r.CreatedAt
            }).ToList();

            var rerankedChunks = await _cohereReranker.RerankAsync(query, chunks, cancellationToken: cancellationToken);

            // Konwertuj z powrotem na SearchResultItem i ustaw RerankScore
            var finalResults = new List<SearchResultItem>();

            foreach (var chunk in rerankedChunks)
            {
                var originalResult = results.First(r => r.Id == chunk.Id);
                originalResult.RerankScore = chunk.LLMRelevanceScore ?? chunk.Similarity;
                finalResults.Add(originalResult);
            }

            _logger.LogDebug("Cohere reranking ukończony, {Count} wyników przerangowanych", finalResults.Count);
            return finalResults;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas Cohere rerank, używanie fallback");
            return await SemanticRerank(results, query, cancellationToken);
        }
    }

    #endregion
}
