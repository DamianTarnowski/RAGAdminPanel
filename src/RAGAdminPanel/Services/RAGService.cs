using Microsoft.AspNetCore.Components.Forms;
using Microsoft.EntityFrameworkCore;
using RAGAdminPanel.Models;
using System.Diagnostics;
using System.Text.Json;
using System.Runtime.CompilerServices;

namespace RAGAdminPanel.Services;

/// <summary>
/// Główna implementacja systemu RAG - orchestrator wszystkich komponentów
/// </summary>
public class RAGService : IRAGService
{
    private readonly IDocumentProcessorService _documentProcessor;
    private readonly IVectorStoreService _vectorStore;
    private readonly ISemanticSearchService _semanticSearch;
    private readonly ILLMService _llmService;
    private readonly IEmbeddingService _embeddingService;
    private readonly IGraphDatabaseService _graphDbService;
    private readonly ILogger<RAGService> _logger;
    private readonly IDbContextFactory<RAGAdminPanel.Data.RAGDbContext> _dbFactory;
    private readonly ITenantProvider _tenantProvider;
    
    // Statistics tracking
    private static readonly Dictionary<string, int> _queryTypeStats = new();
    private static readonly List<double> _responseTimeHistory = new();
    private static int _totalQueries = 0;
    private static readonly DateTime _systemStartTime = DateTime.UtcNow;

    public RAGService(
        IDocumentProcessorService documentProcessor,
        IVectorStoreService vectorStore,
        ISemanticSearchService semanticSearch,
        ILLMService llmService,
        IEmbeddingService embeddingService,
        IGraphDatabaseService graphDbService,
        ILogger<RAGService> logger,
        IDbContextFactory<RAGAdminPanel.Data.RAGDbContext> dbFactory,
        ITenantProvider? tenantProvider = null)
    {
        _documentProcessor = documentProcessor;
        _vectorStore = vectorStore;
        _semanticSearch = semanticSearch;
        _llmService = llmService;
        _embeddingService = embeddingService;
        _graphDbService = graphDbService;
        _logger = logger;
        _dbFactory = dbFactory;
        _tenantProvider = tenantProvider ?? new TenantProvider();
    }


    public async Task<RAGResponse> QueryAsync(string userQuery, RAGOptions? options = null, CancellationToken cancellationToken = default)
    {
        var overallStopwatch = Stopwatch.StartNew();
        options ??= new RAGOptions();

        _logger.LogInformation("Rozpoczynanie RAG query: '{Query}' w trybie {Mode}", userQuery, options.Mode);

        try
        {
            // Setup timeout
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(options.TimeoutSeconds));
            using var combinedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            var response = new RAGResponse
            {
                UserQuery = userQuery,
                Options = options,
                Timestamp = DateTime.UtcNow
            };

            var metrics = new RAGPerformanceMetrics();

            // Mapuj override z QueryMetadata (provider/model/BaseUrl/ApiKey) → LLMOptions
            try
            {
                if (options.QueryMetadata.TryGetValue("llm_provider_override", out var provObj) && provObj is string prov && !string.IsNullOrWhiteSpace(prov))
                    options.LLMOptions.ProviderOverride = prov;
                if (options.QueryMetadata.TryGetValue("llm_model_override", out var modelObj) && modelObj is string model && !string.IsNullOrWhiteSpace(model))
                    options.LLMOptions.ModelOverride = model;
                if (options.QueryMetadata.TryGetValue("llm_base_url_override", out var baseUrlObj) && baseUrlObj is string baseUrl && !string.IsNullOrWhiteSpace(baseUrl))
                    options.LLMOptions.BaseUrlOverride = baseUrl;
                if (options.QueryMetadata.TryGetValue("llm_api_key_override", out var apiKeyObj) && apiKeyObj is string apiKey && !string.IsNullOrWhiteSpace(apiKey))
                    options.LLMOptions.ApiKeyOverride = apiKey;

                // UI Chat.razor przekazuje prostsze klucze: provider/chatModel
                if (options.QueryMetadata.TryGetValue("provider", out var uiProvObj) && uiProvObj is string uiProv && !string.IsNullOrWhiteSpace(uiProv))
                {
                    options.LLMOptions.ProviderOverride = options.LLMOptions.ProviderOverride ?? uiProv;
                    Console.WriteLine($"RAGService: UI Provider override: {uiProv}");
                }
                if (options.QueryMetadata.TryGetValue("chatModel", out var uiModelObj) && uiModelObj is string uiModel && !string.IsNullOrWhiteSpace(uiModel))
                {
                    options.LLMOptions.ModelOverride = options.LLMOptions.ModelOverride ?? uiModel;
                    Console.WriteLine($"RAGService: UI Model override: {uiModel}");
                }
                
                // Debug: pokaż wszystkie metadata keys
                Console.WriteLine($"RAGService: QueryMetadata keys: {(options.QueryMetadata?.Keys != null ? string.Join(", ", options.QueryMetadata.Keys) : "NULL")}");
                
                // Debug: sprawdź czy API key override jest ustawiony
                if (options.QueryMetadata.TryGetValue("llm_api_key_override", out var apiKeyOverride))
                {
                    Console.WriteLine($"RAGService: ✅ API Key override found: {(string.IsNullOrWhiteSpace(apiKeyOverride?.ToString()) ? "EMPTY" : "EXISTS")}");
                    if (!string.IsNullOrWhiteSpace(apiKeyOverride?.ToString()))
                    {
                        Console.WriteLine($"RAGService: Setting LLMOptions.ApiKeyOverride");
                        options.LLMOptions.ApiKeyOverride = apiKeyOverride.ToString();
                    }
                }
                else
                {
                    Console.WriteLine($"RAGService: ❌ No API Key override in QueryMetadata");
                }

                // ef_search override – przekaż do SearchOptions jako metadane (obsłużymy niżej w vector store)
                if (options.QueryMetadata.TryGetValue("ef_search", out var efObj))
                {
                    options.SearchOptions.MetadataFilters["ef_search_override"] = efObj!;
                }
            }
            catch { /* best-effort */ }

            // 0. PRE-ANALYZE (krótka analiza i ewentualny rewrite zapytania)
            var effectiveQuery = userQuery;
            QueryImprovementSuggestion? preSuggestion = null;
            try
            {
                using var preCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(preCts.Token, combinedCts.Token);
                preSuggestion = await _llmService.AnalyzeAndImproveQueryAsync(userQuery, linked.Token);
                if (!string.IsNullOrWhiteSpace(preSuggestion?.ImprovedQuery))
                {
                    effectiveQuery = preSuggestion.ImprovedQuery.Trim();
                }
                if (options.EnableVerboseLogging)
                {
                    _logger.LogInformation("[RAG.Verbose] PreAnalysis: ImprovedQuery='{Improved}', Entities={Entities}, NeedGraph={NeedGraph}",
                        preSuggestion?.ImprovedQuery,
                        preSuggestion?.Entities is null ? "[]" : string.Join(", ", preSuggestion.Entities),
                        preSuggestion?.NeedGraphExpansion == true);
                }
            }
            catch { /* best-effort */ }

            // 0b. Override szybkim modelem analizy/reranku (z UI Settings → domyślny provider/model)
            try
            {
                await using var uiDb = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider);
                var ui = await uiDb.UiSettings.AsNoTracking().OrderByDescending(x => x.UpdatedAt).FirstOrDefaultAsync();
                if (ui is not null && !string.IsNullOrWhiteSpace(ui.Data))
                {
                    var json = System.Text.Json.JsonDocument.Parse(ui.Data);
                    var root = json.RootElement;
                    if (root.TryGetProperty("AnalysisProvider", out var ap))
                    {
                        options.LLMOptions.ProviderOverride = ap.GetString();
                    }
                    if (root.TryGetProperty("AnalysisModelGemini", out var mg) && (options.LLMOptions.ProviderOverride ?? "") == "GoogleGemini")
                    {
                        options.LLMOptions.ModelOverride = mg.GetString();
                    }
                    if (root.TryGetProperty("AnalysisModelOpenAI", out var mo) && (options.LLMOptions.ProviderOverride ?? "") == "OpenAI")
                    {
                        options.LLMOptions.ModelOverride = mo.GetString();
                    }
                    // Chat LLM – jeśli ustawiono w UI, użyj tych wartości jako override (daje live-config bez restartu)
                    if (root.TryGetProperty("ChatProvider", out var cp))
                    {
                        var chatProv = cp.GetString();
                        if (!string.IsNullOrWhiteSpace(chatProv))
                        {
                            options.LLMOptions.ProviderOverride ??= chatProv;
                        }
                    }
                    if ((options.LLMOptions.ProviderOverride ?? "") == "OpenAI")
                    {
                        if (root.TryGetProperty("ChatOpenAIApiKey", out var cak))
                        {
                            var apiKey = cak.GetString();
                            if (!string.IsNullOrWhiteSpace(apiKey))
                            {
                                options.LLMOptions.ApiKeyOverride = apiKey;
                                // Ustaw bazowy URL dla OpenAI, jeśli nie ustawiono
                                options.LLMOptions.BaseUrlOverride ??= "https://api.openai.com/v1";
                            }
                        }
                        if (root.TryGetProperty("ChatOpenAIModel", out var cm))
                        {
                            var model = cm.GetString();
                            if (!string.IsNullOrWhiteSpace(model))
                            {
                                options.LLMOptions.ModelOverride ??= model;
                            }
                        }
                    }
                    // Azure OpenAI
                    if ((options.LLMOptions.ProviderOverride ?? "") == "AzureOpenAI")
                    {
                        if (root.TryGetProperty("ChatAzureApiKey", out var akey))
                        {
                            var apiKey = akey.GetString();
                            if (!string.IsNullOrWhiteSpace(apiKey))
                            {
                                options.LLMOptions.ApiKeyOverride = apiKey;
                            }
                        }
                        if (root.TryGetProperty("ChatAzureEndpoint", out var aep))
                        {
                            var endpoint = aep.GetString();
                            if (!string.IsNullOrWhiteSpace(endpoint))
                            {
                                options.LLMOptions.BaseUrlOverride = endpoint;
                            }
                        }
                        if (root.TryGetProperty("ChatAzureDeployment", out var adm))
                        {
                            var deployment = adm.GetString();
                            if (!string.IsNullOrWhiteSpace(deployment))
                            {
                                options.LLMOptions.ModelOverride ??= deployment;
                            }
                        }
                    }
                    // OpenRouter (OpenAI-compatible)
                    if ((options.LLMOptions.ProviderOverride ?? "") == "OpenRouter")
                    {
                        if (root.TryGetProperty("OpenRouterApiKey", out var orKey))
                        {
                            var apiKey = orKey.GetString();
                            if (!string.IsNullOrWhiteSpace(apiKey))
                            {
                                options.LLMOptions.ApiKeyOverride = apiKey;
                            }
                        }
                        if (root.TryGetProperty("OpenRouterBaseUrl", out var orUrl))
                        {
                            var baseUrl = orUrl.GetString();
                            if (!string.IsNullOrWhiteSpace(baseUrl))
                            {
                                options.LLMOptions.BaseUrlOverride = baseUrl;
                            }
                        }
                        if (root.TryGetProperty("OpenRouterModel", out var orm))
                        {
                            var model = orm.GetString();
                            if (!string.IsNullOrWhiteSpace(model))
                            {
                                options.LLMOptions.ModelOverride ??= model;
                            }
                        }
                    }
                    // Custom OpenAI-compatible
                    if ((options.LLMOptions.ProviderOverride ?? "") == "CustomOpenAI")
                    {
                        if (root.TryGetProperty("CustomOpenAIApiKey", out var ck))
                        {
                            var apiKey = ck.GetString();
                            if (!string.IsNullOrWhiteSpace(apiKey))
                            {
                                options.LLMOptions.ApiKeyOverride = apiKey;
                            }
                        }
                        if (root.TryGetProperty("CustomOpenAIBaseUrl", out var cbu))
                        {
                            var baseUrl = cbu.GetString();
                            if (!string.IsNullOrWhiteSpace(baseUrl))
                            {
                                options.LLMOptions.BaseUrlOverride = baseUrl;
                            }
                        }
                        if (root.TryGetProperty("CustomOpenAIChatModel", out var ccm))
                        {
                            var model = ccm.GetString();
                            if (!string.IsNullOrWhiteSpace(model))
                            {
                                options.LLMOptions.ModelOverride ??= model;
                            }
                        }
                    }
                    // Google Gemini API key override 
                    if ((options.LLMOptions.ProviderOverride ?? "") == "GoogleGemini")
                    {
                        if (root.TryGetProperty("ChatGeminiApiKey", out var gak))
                        {
                            var apiKey = gak.GetString();
                            if (!string.IsNullOrWhiteSpace(apiKey))
                            {
                                options.LLMOptions.ApiKeyOverride = apiKey;
                                // Ustaw bazowy URL dla Google Gemini, jeśli nie ustawiono
                                options.LLMOptions.BaseUrlOverride ??= "https://generativelanguage.googleapis.com/v1beta";
                            }
                        }
                        if (root.TryGetProperty("ChatGeminiModel", out var gcm))
                        {
                            var model = gcm.GetString();
                            if (!string.IsNullOrWhiteSpace(model))
                            {
                                options.LLMOptions.ModelOverride ??= model;
                            }
                        }
                    }
                    // Przekaż ustawienia fuzji do SearchOptions
                    if (root.TryGetProperty("FusionStrategy", out var fs))
                    {
                        options.SearchOptions.FusionStrategy = Enum.TryParse<FusionStrategy>(fs.GetString(), true, out var f) ? f : FusionStrategy.Weighted;
                    }
                    if (root.TryGetProperty("SemanticWeight", out var sw) && sw.TryGetDouble(out var swd))
                    {
                        options.SearchOptions.SemanticWeight = Math.Clamp(swd, 0.0, 1.0);
                    }
                    if (root.TryGetProperty("RrfK", out var rk) && rk.TryGetInt32(out var rki))
                    {
                        options.SearchOptions.RrfK = Math.Max(1, rki);
                    }
                    if (root.TryGetProperty("VerboseLogging", out var vl) && (vl.ValueKind == System.Text.Json.JsonValueKind.True || vl.ValueKind == System.Text.Json.JsonValueKind.False))
                    {
                        options.EnableVerboseLogging = vl.GetBoolean();
                        options.SearchOptions.EnableVerboseLogging = options.EnableVerboseLogging;
                    }
                }
            }
            catch { /* non-blocking */ }

            // 1. SEARCH PHASE - Retrieve relevant documents
            _logger.LogDebug("Faza 1: Wyszukiwanie semantyczne");
            if (options.EnableVerboseLogging)
            {
                _logger.LogInformation("[RAG.Verbose] SearchOptions: Hybrid={Hybrid}, SemanticWeight={W}, Fusion={Fusion}, RRF_K={K}, Filters: Types=[{Types}], TitleIncludes=[{Titles}]",
                    options.UseHybridSearch,
                    options.SearchOptions.SemanticWeight,
                    options.SearchOptions.FusionStrategy,
                    options.SearchOptions.RrfK,
                    string.Join(",", options.SearchOptions.FileTypes),
                    string.Join(",", options.SearchOptions.TitleIncludes));
            }
            var searchStopwatch = Stopwatch.StartNew();

            // Jeśli przekazano BotId w metadanych, przekaż go do SearchOptions i zastosuj konfigurację bota
            if (options.QueryMetadata.TryGetValue("botId", out var botObj))
            {
                if (botObj is Guid g)
                    options.SearchOptions.BotId = g;
                else if (botObj is string s && Guid.TryParse(s, out var gs))
                    options.SearchOptions.BotId = gs;

                // Spróbuj wczytać konfigurację bota z DB i nadpisać opcje
                try
                {
                    using var scope = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    if (options.SearchOptions.BotId.HasValue)
                    {
                        await using var botDb = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider);
                        var bot = await botDb.Bots.AsNoTracking().FirstOrDefaultAsync(b => b.Id == options.SearchOptions.BotId.Value, scope.Token);
                        if (bot != null && !string.IsNullOrWhiteSpace(bot.ConfigJson))
                        {
                            var cfg = System.Text.Json.JsonSerializer.Deserialize<RAGAdminPanel.Models.BotConfig>(bot.ConfigJson) ?? new();
                            // RAG
                            if (cfg.UseHybridSearch.HasValue) options.UseHybridSearch = cfg.UseHybridSearch.Value;
                            if (cfg.SimilarityThreshold.HasValue) options.SearchOptions.SimilarityThreshold = cfg.SimilarityThreshold.Value;
                            if (cfg.MaxResults.HasValue) options.SearchOptions.MaxResults = cfg.MaxResults.Value;
                            if (cfg.IncludeContext.HasValue) options.SearchOptions.IncludeContext = cfg.IncludeContext.Value;
                            if (cfg.ContextChunks.HasValue) options.SearchOptions.ContextChunks = cfg.ContextChunks.Value;
                            if (cfg.EmbeddingModelFilter is not null) options.SearchOptions.EmbeddingModel = cfg.EmbeddingModelFilter;
                            if (cfg.SemanticWeight.HasValue) options.SearchOptions.SemanticWeight = cfg.SemanticWeight.Value;
                            if (cfg.UseReranking.HasValue) options.SearchOptions.UseReranking = cfg.UseReranking.Value;
                            if (!string.IsNullOrWhiteSpace(cfg.RerankingStrategy) && Enum.TryParse<RerankingStrategy>(cfg.RerankingStrategy, true, out var rs))
                                options.SearchOptions.RerankingStrategy = rs;
                            if (cfg.EfSearchOverride.HasValue)
                                options.QueryMetadata["ef_search"] = cfg.EfSearchOverride.Value;
                            if (cfg.AllowedFileTypes != null && cfg.AllowedFileTypes.Length > 0)
                                options.SearchOptions.FileTypes = cfg.AllowedFileTypes.ToList();
                            if (cfg.TitleIncludes != null && cfg.TitleIncludes.Length > 0)
                                options.SearchOptions.TitleIncludes = cfg.TitleIncludes.ToList();
                            if (cfg.CreatedAfter.HasValue)
                                options.SearchOptions.DocCreatedAfter = cfg.CreatedAfter.Value;
                            if (cfg.CreatedBefore.HasValue)
                                options.SearchOptions.DocCreatedBefore = cfg.CreatedBefore.Value;

                            // LLM
                            if (cfg.Temperature.HasValue) options.LLMOptions.Temperature = cfg.Temperature.Value;
                            if (cfg.MaxTokens.HasValue) options.LLMOptions.MaxTokens = cfg.MaxTokens.Value;
                            if (cfg.TopP.HasValue) options.LLMOptions.TopP = cfg.TopP.Value;
                            if (cfg.FrequencyPenalty.HasValue) options.LLMOptions.FrequencyPenalty = cfg.FrequencyPenalty.Value;
                            if (cfg.PresencePenalty.HasValue) options.LLMOptions.PresencePenalty = cfg.PresencePenalty.Value;
                            if (!string.IsNullOrWhiteSpace(cfg.Language)) options.LLMOptions.Language = cfg.Language;
                            if (cfg.IncludeSources.HasValue) options.LLMOptions.IncludeSources = cfg.IncludeSources.Value;
                            if (cfg.IncludeConfidence.HasValue) options.LLMOptions.IncludeConfidence = cfg.IncludeConfidence.Value;
                            // Skopiuj override pola do LLMOptions dla wygody warstwy LLMService (jeśli będzie obsługiwać)
                            options.LLMOptions.ProviderOverride = cfg.LlmProvider ?? options.LLMOptions.ProviderOverride;
                            options.LLMOptions.ModelOverride = cfg.LlmModel ?? options.LLMOptions.ModelOverride;
                            options.LLMOptions.BaseUrlOverride = cfg.LlmBaseUrl ?? options.LLMOptions.BaseUrlOverride;
                            options.LLMOptions.ApiKeyOverride = cfg.LlmApiKey ?? options.LLMOptions.ApiKeyOverride;

                            // Provider/model override metadata (dla ILLMService do wyboru runtime providera)
                            if (!string.IsNullOrWhiteSpace(cfg.LlmProvider))
                                options.QueryMetadata["llm_provider_override"] = cfg.LlmProvider!;
                            if (!string.IsNullOrWhiteSpace(cfg.LlmModel))
                                options.QueryMetadata["llm_model_override"] = cfg.LlmModel!;
                            if (!string.IsNullOrWhiteSpace(cfg.LlmBaseUrl))
                                options.QueryMetadata["llm_base_url_override"] = cfg.LlmBaseUrl!;
                            if (!string.IsNullOrWhiteSpace(cfg.LlmApiKey))
                                options.QueryMetadata["llm_api_key_override"] = cfg.LlmApiKey!;
                        }
                    }
                }
                catch { /* best-effort, nie blokujemy */ }
            }

            response.SearchResults = options.UseHybridSearch
                ? await _semanticSearch.HybridSearchAsync(effectiveQuery, options.SearchOptions, combinedCts.Token)
                : await _semanticSearch.SearchAsync(effectiveQuery, options.SearchOptions, combinedCts.Token);

            searchStopwatch.Stop();
            metrics.SearchTime = searchStopwatch.Elapsed;
            metrics.DocumentsSearched = response.SearchResults.Results.Count;

            // Check if we found relevant results
            if (!response.SearchResults.Results.Any())
            {
                response.Response = "Nie znalazłem odpowiednich dokumentów w bazie wiedzy, które pomogłyby mi odpowiedzieć na Twoje pytanie. Spróbuj przeformułować zapytanie lub zadać bardziej szczegółowe pytanie.";
                response.OverallConfidence = 0.1;
                response.Warnings.Add("Brak wyników wyszukiwania - odpowiedź może być niepełna");
                
                overallStopwatch.Stop();
                metrics.TotalResponseTime = overallStopwatch.Elapsed;
                response.Performance = metrics;
                
                return response;
            }

            // 1b. Optional: Graph expansion jeśli zasugerowane
            try
            {
                if (preSuggestion?.NeedGraphExpansion == true && preSuggestion.Entities.Any())
                {
                    var hints = preSuggestion.GraphHints ?? new GraphQueryHints();
                    var maxHops = Math.Clamp(hints.MaxHops, 1, 3);
                    var limit = Math.Clamp(hints.Limit, 5, 30);

                    var graphFacts = new List<SearchResultItem>();
                    foreach (var entity in preSuggestion.Entities.Take(3))
                    {
                        var cypher = GraphQueryTemplates.BuildRelatedEntitiesCypher(maxHops, limit);

                        var parameters = new Dictionary<string, object> { ["name"] = entity };
                        var graphResult = await _graphDbService.ExecuteCypherQueryAsync(cypher, parameters, combinedCts.Token);

                        var related = new List<string>();
                        foreach (var rec in graphResult.Records)
                        {
                            if (rec.TryGetValue("related", out var val) && val is IEnumerable<object> arr)
                            {
                                related.AddRange(arr.Select(o => o?.ToString() ?? string.Empty).Where(s => !string.IsNullOrWhiteSpace(s)));
                            }
                        }

                        if (related.Count > 0)
                        {
                            var content = $"Encja: {entity}\nPowiązane: {string.Join(", ", related.Distinct().Take(20))}";
                            graphFacts.Add(new SearchResultItem
                            {
                                Id = Guid.NewGuid(),
                                DocumentId = Guid.Empty,
                                DocumentTitle = $"Graph: {entity}",
                                Content = content,
                                SimilarityScore = 0.5,
                                CreatedAt = DateTime.UtcNow,
                                MatchInfo = new MatchInfo { MatchType = MatchType.Contextual, Confidence = 0.5 },
                                Metadata = new Dictionary<string, object> { ["graph_entity"] = entity }
                            });
                        }
                    }

                    if (graphFacts.Count > 0)
                    {
                        // Dołącz fakty grafowe na czoło listy
                        response.SearchResults.Results = graphFacts.Concat(response.SearchResults.Results).ToList();
                        if (options.EnableVerboseLogging)
                        {
                            _logger.LogInformation("[RAG.Verbose] GraphExpansion: Added {Count} facts for entities: {Entities}", graphFacts.Count, string.Join(", ", preSuggestion.Entities.Take(3)));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Graph expansion nie powiodła się – pomijam");
            }

            // 2. GENERATION PHASE - Generate response using LLM
            _logger.LogDebug("Faza 2: Generowanie odpowiedzi przez LLM");
            var llmStopwatch = Stopwatch.StartNew();

            response.LLMResponse = await _llmService.GenerateResponseAsync(
                userQuery, 
                response.SearchResults.Results, 
                options.LLMOptions, 
                combinedCts.Token);

            llmStopwatch.Stop();
            metrics.LLMGenerationTime = llmStopwatch.Elapsed;
            metrics.TokensUsed = response.LLMResponse.Metadata.TokensUsed;

            response.Response = response.LLMResponse.Response;
            response.OverallConfidence = CalculateOverallConfidence(response.SearchResults, response.LLMResponse);
            if (options.EnableVerboseLogging)
            {
                _logger.LogInformation("[RAG.Verbose] Generation: Tokens={Tokens}, Model={Model}, Confidence={Conf:F2}",
                    response.LLMResponse.Metadata.TokensUsed,
                    response.LLMResponse.Metadata.ModelUsed,
                    response.LLMResponse.Confidence);
                // pokaż top-5 źródeł i ich score po fuzji
                foreach (var (it, idx) in response.SearchResults.Results.Take(5).Select((x,i)=>(x,i)))
                {
                    _logger.LogInformation("[RAG.Verbose] Top{Idx}: Doc='{Title}', DocId={DocId}, Score={Score:F3}, Match={Match}",
                        idx+1, it.DocumentTitle, it.DocumentId, it.RerankScore ?? it.SimilarityScore, it.MatchInfo.MatchType);
                }
            }

            // 3. ENHANCEMENT PHASE - Follow-up questions and quality assessment
            if (options.GenerateFollowUp)
            {
                _logger.LogDebug("Faza 3a: Generowanie follow-up pytań");
                response.FollowUpQuestions = response.LLMResponse.FollowUpQuestions;
            }

            if (options.AssessQuality)
            {
                _logger.LogDebug("Faza 3b: Ocena jakości odpowiedzi");
                response.QualityAssessment = await _llmService.AssessResponseQualityAsync(
                    userQuery, 
                    response.Response, 
                    response.SearchResults.Results, 
                    combinedCts.Token);
            }

            // 4. ANALYSIS PHASE - Query improvement suggestions
            if (response.OverallConfidence < 0.7)
            {
                _logger.LogDebug("Faza 4: Generowanie sugestii ulepszeń zapytania");
                response.QuerySuggestions = await _llmService.AnalyzeAndImproveQueryAsync(userQuery, combinedCts.Token);
            }

            // Add warnings based on quality
            if (response.OverallConfidence < 0.5)
            {
                response.Warnings.Add("Niska pewność odpowiedzi - rozważ doprecyzowanie pytania");
            }

            if (response.SearchResults.Results.Count < 3)
            {
                response.Warnings.Add("Znaleziono mało źródeł - odpowiedź może być niepełna");
            }

            overallStopwatch.Stop();
            metrics.TotalResponseTime = overallStopwatch.Elapsed;
            metrics.CacheHit = response.SearchResults.Metadata.UsedCache;
            // Dodatkowe metryki dla oceny
            try
            {
                metrics.AdditionalMetrics["fulltext_rank_min"] = response.SearchResults.Metadata.FullTextRankMin;
                metrics.AdditionalMetrics["fulltext_rank_max"] = response.SearchResults.Metadata.FullTextRankMax;
                metrics.AdditionalMetrics["semantic_weight"] = response.SearchResults.Metadata.SemanticWeightUsed;
                metrics.AdditionalMetrics["candidates"] = response.SearchResults.Results.Count;
            }
            catch { }
            response.Performance = metrics;

            // Update statistics
            UpdateStatistics(userQuery, metrics.TotalResponseTime, options.Mode);

            _logger.LogInformation("RAG query ukończony w {ElapsedMs}ms, confidence: {Confidence:F2}, sources: {SourceCount}", 
                overallStopwatch.ElapsedMilliseconds, response.OverallConfidence, response.SearchResults.Results.Count);

            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("RAG query anulowany przez użytkownika");
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("RAG query przekroczył timeout {TimeoutSeconds}s", options.TimeoutSeconds);
            throw new TimeoutException($"Zapytanie RAG przekroczyło timeout {options.TimeoutSeconds} sekund");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas przetwarzania RAG query: '{Query}'", userQuery);
            throw;
        }
    }

    public async Task<RAGResponse> QueryWithConversationAsync(
        string userQuery,
        List<ConversationMessage> conversationHistory,
        RAGOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new RAGOptions();
        options.Mode = RAGMode.Conversational;

        _logger.LogInformation("Rozpoczynanie konwersacyjnego RAG query z historią {HistoryCount} wiadomości", conversationHistory.Count);

        var overallStopwatch = Stopwatch.StartNew();
        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(options.TimeoutSeconds));
            using var combinedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            var response = new RAGResponse
            {
                UserQuery = userQuery,
                Options = options,
                Timestamp = DateTime.UtcNow
            };

            var metrics = new RAGPerformanceMetrics();

            // 0. PRE-ANALYZE with last messages (rewrite + hints)
            var effectiveQuery = userQuery;
            QueryImprovementSuggestion? preSuggestion = null;
            try
            {
                using var preCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(preCts.Token, combinedCts.Token);
                preSuggestion = await _llmService.AnalyzeAndImproveQueryAsync(userQuery, conversationHistory.TakeLast(5).ToList(), linked.Token);
                if (!string.IsNullOrWhiteSpace(preSuggestion?.ImprovedQuery))
                {
                    effectiveQuery = preSuggestion.ImprovedQuery.Trim();
                }
            }
            catch { /* best-effort */ }

            // 1. SEARCH
            var searchStopwatch = Stopwatch.StartNew();
            var search = options.UseHybridSearch
                ? await _semanticSearch.HybridSearchAsync(effectiveQuery, options.SearchOptions, combinedCts.Token)
                : await _semanticSearch.SearchAsync(effectiveQuery, options.SearchOptions, combinedCts.Token);
            searchStopwatch.Stop();
            metrics.SearchTime = searchStopwatch.Elapsed;
            metrics.DocumentsSearched = search.Results.Count;
            response.SearchResults = search;

            if (!search.Results.Any())
            {
                response.Response = "Nie znalazłem odpowiednich dokumentów w bazie wiedzy, które pomogłyby mi odpowiedzieć na Twoje pytanie. Spróbuj doprecyzować zapytanie.";
                response.OverallConfidence = 0.1;
                response.Warnings.Add("Brak wyników wyszukiwania - odpowiedź może być niepełna");
                overallStopwatch.Stop();
                metrics.TotalResponseTime = overallStopwatch.Elapsed;
                response.Performance = metrics;
                return response;
            }

            // 1b. Optional graph expansion (based on preSuggestion)
            try
            {
                if (preSuggestion?.NeedGraphExpansion == true && preSuggestion.Entities.Any())
                {
                    var hints = preSuggestion.GraphHints ?? new GraphQueryHints();
                    var maxHops = Math.Clamp(hints.MaxHops, 1, 3);
                    var limit = Math.Clamp(hints.Limit, 5, 30);

                    var graphFacts = new List<SearchResultItem>();
                    foreach (var entity in preSuggestion.Entities.Take(3))
                    {
                        var cypher = $@"
MATCH (e:Entity {{Name: $name}})
OPTIONAL MATCH (e)-[:RELATED_TO*1..{maxHops}]-(e2:Entity)
WITH e, collect(distinct e2.Name)[..{limit}] AS related
RETURN e.Name AS name, related";

                        var parameters = new Dictionary<string, object> { ["name"] = entity };
                        var graphResult = await _graphDbService.ExecuteCypherQueryAsync(cypher, parameters, combinedCts.Token);

                        var related = new List<string>();
                        foreach (var rec in graphResult.Records)
                        {
                            if (rec.TryGetValue("related", out var val) && val is IEnumerable<object> arr)
                            {
                                related.AddRange(arr.Select(o => o?.ToString() ?? string.Empty).Where(s => !string.IsNullOrWhiteSpace(s)));
                            }
                        }

                        if (related.Count > 0)
                        {
                            var content = $"Encja: {entity}\nPowiązane: {string.Join(", ", related.Distinct().Take(20))}";
                            graphFacts.Add(new SearchResultItem
                            {
                                Id = Guid.NewGuid(),
                                DocumentId = Guid.Empty,
                                DocumentTitle = $"Graph: {entity}",
                                Content = content,
                                SimilarityScore = 0.5,
                                CreatedAt = DateTime.UtcNow,
                                MatchInfo = new MatchInfo { MatchType = MatchType.Contextual, Confidence = 0.5 },
                                Metadata = new Dictionary<string, object> { ["graph_entity"] = entity }
                            });
                        }
                    }

                    if (graphFacts.Count > 0)
                    {
                        response.SearchResults.Results = graphFacts.Concat(response.SearchResults.Results).ToList();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Graph expansion (conversational) nie powiodła się – pomijam");
            }

            // 2. GENERATION (conversational)
            var llmStopwatch = Stopwatch.StartNew();
            var conversationalLLMResponse = await _llmService.GenerateConversationalResponseAsync(
                userQuery,
                response.SearchResults.Results,
                conversationHistory,
                options.LLMOptions,
                combinedCts.Token);
            llmStopwatch.Stop();
            metrics.LLMGenerationTime = llmStopwatch.Elapsed;
            metrics.TokensUsed = conversationalLLMResponse.Metadata.TokensUsed;

            response.LLMResponse = conversationalLLMResponse;
            response.Response = conversationalLLMResponse.Response;
            response.OverallConfidence = CalculateOverallConfidence(response.SearchResults, conversationalLLMResponse);

            overallStopwatch.Stop();
            metrics.TotalResponseTime = overallStopwatch.Elapsed;
            response.Performance = metrics;
            return response;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Conversational RAG przekroczył timeout {TimeoutSeconds}s", options.TimeoutSeconds);
            throw new TimeoutException($"Conversational RAG przekroczył timeout {options.TimeoutSeconds} sekund");
        }
    }

    public async IAsyncEnumerable<string> QueryWithConversationStreamAsync(
        string userQuery,
        List<ConversationMessage> conversationHistory,
        RAGOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        options ??= new RAGOptions { Mode = RAGMode.Conversational };

        // Mapuj override z QueryMetadata (provider/model/BaseUrl/ApiKey) → LLMOptions
        try
        {
            if (options.QueryMetadata.TryGetValue("llm_provider_override", out var provObj) && provObj is string prov && !string.IsNullOrWhiteSpace(prov))
                options.LLMOptions.ProviderOverride = prov;
            if (options.QueryMetadata.TryGetValue("llm_model_override", out var modelObj) && modelObj is string model && !string.IsNullOrWhiteSpace(model))
                options.LLMOptions.ModelOverride = model;
            if (options.QueryMetadata.TryGetValue("llm_base_url_override", out var baseUrlObj) && baseUrlObj is string baseUrl && !string.IsNullOrWhiteSpace(baseUrl))
                options.LLMOptions.BaseUrlOverride = baseUrl;
            if (options.QueryMetadata.TryGetValue("llm_api_key_override", out var apiKeyObj) && apiKeyObj is string apiKey && !string.IsNullOrWhiteSpace(apiKey))
                options.LLMOptions.ApiKeyOverride = apiKey;

            // UI Chat.razor przekazuje prostsze klucze: provider/chatModel
            if (options.QueryMetadata.TryGetValue("provider", out var uiProvObj) && uiProvObj is string uiProv && !string.IsNullOrWhiteSpace(uiProv))
            {
                options.LLMOptions.ProviderOverride = options.LLMOptions.ProviderOverride ?? uiProv;
            }
            if (options.QueryMetadata.TryGetValue("chatModel", out var uiModelObj) && uiModelObj is string uiModel && !string.IsNullOrWhiteSpace(uiModel))
            {
                options.LLMOptions.ModelOverride = options.LLMOptions.ModelOverride ?? uiModel;
            }
            
            // API key override
            if (options.QueryMetadata.TryGetValue("llm_api_key_override", out var apiKeyOverride))
            {
                if (!string.IsNullOrWhiteSpace(apiKeyOverride?.ToString()))
                {
                    options.LLMOptions.ApiKeyOverride = apiKeyOverride.ToString();
                }
            }

            // ef_search override – przekaż do SearchOptions jako metadane (obsłużymy niżej w vector store)
            if (options.QueryMetadata.TryGetValue("ef_search", out var efObj))
            {
                options.SearchOptions.MetadataFilters["ef_search_override"] = efObj!;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error processing QueryMetadata in streaming conversational query");
        }

        // 1) faza wyszukiwania (blokująca, żeby mieć kontekst)
        var search = options.UseHybridSearch
            ? await _semanticSearch.HybridSearchAsync(userQuery, options.SearchOptions, cancellationToken)
            : await _semanticSearch.SearchAsync(userQuery, options.SearchOptions, cancellationToken);

        // 2) streaming generacji odpowiedzi
        await foreach (var chunk in _llmService.GenerateConversationalResponseStreamAsync(
            userQuery, search.Results, conversationHistory, options.LLMOptions, cancellationToken))
        {
            yield return chunk;
        }
    }

    public async Task<DocumentIngestionResult> IngestDocumentAsync(
        IBrowserFile file,
        DocumentIngestionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        options ??= new DocumentIngestionOptions();

        _logger.LogInformation("Rozpoczynanie ingestii dokumentu: {FileName} ({FileSize} bytes)", file.Name, file.Size);

        try
        {
            var result = new DocumentIngestionResult();

            // 1. Process document
            var processingResult = await _documentProcessor.ProcessDocumentAsync(file, options.ProcessingOptions, cancellationToken);
            
            if (!processingResult.Success)
            {
                result.Success = false;
                result.Message = processingResult.Errors.FirstOrDefault() ?? "Błąd przetwarzania dokumentu";
                result.Errors.AddRange(processingResult.Errors);
                return result;
            }

            result.ProcessingResult = processingResult;
            result.DocumentId = processingResult.Document.Id;

            // 2. Store in vector database
            await _vectorStore.StoreDocumentAsync(processingResult.Document, cancellationToken);

            // 3. Generate embeddings if requested
            if (options.GenerateEmbeddings && processingResult.Document.Chunks.Any())
            {
                // Przekazanie informacji o providerze (opcjonalnie) w metadanych dokumentu
                if (!string.IsNullOrWhiteSpace(options.ProcessingOptions.EmbeddingProviderOverride))
                {
                    processingResult.Document.Metadata["embeddingProviderOverride"] = options.ProcessingOptions.EmbeddingProviderOverride!;
                }

                result.EmbeddingsGenerated = await _vectorStore.StoreEmbeddingsAsync(
                    processingResult.Document.Id,
                    processingResult.Document.Chunks,
                    cancellationToken);
            }

            // 3b. Update graph database (document + chunks)
            try
            {
                await _graphDbService.AddDocumentNodeAsync(processingResult.Document, cancellationToken);
                foreach (var chunk in processingResult.Document.Chunks)
                {
                    await _graphDbService.AddChunkNodeAsync(
                        chunk.Id.ToString(),
                        processingResult.Document.Id.ToString(),
                        chunk.Content,
                        chunk.Metadata,
                        cancellationToken);
                }
                // 3c. Auto-link relacji przez LLM (opcjonalnie)
                if (options.Metadata.TryGetValue("autoGraphLink", out var autoLinkObj)
                    && autoLinkObj is bool autoLinkEnabled
                    && autoLinkEnabled)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await AutoLinkDocumentInGraphAsync(processingResult.Document.Id, 0.6, cancellationToken);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Automatyczne linkowanie grafu nie powiodło się dla dokumentu {DocumentId}", processingResult.Document.Id);
                        }
                    }, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Graf: nie udało się zaktualizować grafu dla dokumentu {DocumentId}", processingResult.Document.Id);
            }

            // 4. Extract insights if requested
            if (options.ExtractInsights)
            {
                result.Insights = await _llmService.ExtractDocumentInsightsAsync(
                    processingResult.Document,
                    InsightExtractionType.All,
                    cancellationToken);

                // Zapisz kluczowe metadane (summary, keyPoints, tags, topics)
                try
                {
                    if (result.Insights is not null)
                    {
                        processingResult.Document.Metadata["summary"] = result.Insights.Summary;
                        processingResult.Document.Metadata["keyPoints"] = result.Insights.KeyPoints;
                        processingResult.Document.Metadata["topics"] = result.Insights.MainTopics;
                        processingResult.Document.Metadata["tags"] = result.Insights.SuggestedTags;
                        await _vectorStore.UpdateDocumentAsync(processingResult.Document, cancellationToken);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Nie udało się zaktualizować metadanych dokumentu insightami");
                }
            }

            // 5. Update document with additional metadata
            if (options.Metadata.Any() || options.Tags.Any())
            {
                foreach (var kvp in options.Metadata)
                {
                    processingResult.Document.Metadata[kvp.Key] = kvp.Value;
                }
                if (options.Tags.Any())
                {
                    processingResult.Document.Metadata["tags"] = options.Tags;
                }
                
                await _vectorStore.UpdateDocumentAsync(processingResult.Document, cancellationToken);
            }

            stopwatch.Stop();
            result.ProcessingTime = stopwatch.Elapsed;
            result.Success = true;
            result.Message = $"Dokument '{file.Name}' pomyślnie przetworzony";

            _logger.LogInformation("Ingestia dokumentu ukończona w {ElapsedMs}ms, chunks: {ChunkCount}, embeddings: {EmbeddingCount}",
                stopwatch.ElapsedMilliseconds, processingResult.Document.Chunks.Count, result.EmbeddingsGenerated);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas ingestii dokumentu: {FileName}", file.Name);
            
            return new DocumentIngestionResult
            {
                Success = false,
                Message = $"Błąd podczas przetwarzania dokumentu: {ex.Message}",
                Errors = new List<string> { ex.Message },
                ProcessingTime = stopwatch.Elapsed
            };
        }
    }

    public async Task<DocumentIngestionResult> IngestTextAsync(
        string title,
        string content,
        DocumentIngestionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        options ??= new DocumentIngestionOptions();

        _logger.LogInformation("Rozpoczynanie ingestii tekstu: '{Title}'", title);

        try
        {
            var result = new DocumentIngestionResult();

            // Process text as document
            var processingResult = await _documentProcessor.ProcessTextAsync(content, title, options.ProcessingOptions, cancellationToken);
            
            if (!processingResult.Success)
            {
                result.Success = false;
                result.Message = processingResult.Errors.FirstOrDefault() ?? "Błąd przetwarzania dokumentu";
                result.Errors.AddRange(processingResult.Errors);
                return result;
            }

            result.ProcessingResult = processingResult;
            result.DocumentId = processingResult.Document.Id;

            // Store and process embeddings
            await _vectorStore.StoreDocumentAsync(processingResult.Document, cancellationToken);

            if (options.GenerateEmbeddings && processingResult.Document.Chunks.Any())
            {
                if (!string.IsNullOrWhiteSpace(options.ProcessingOptions.EmbeddingProviderOverride))
                {
                    processingResult.Document.Metadata["embeddingProviderOverride"] = options.ProcessingOptions.EmbeddingProviderOverride!;
                }
                result.EmbeddingsGenerated = await _vectorStore.StoreEmbeddingsAsync(
                    processingResult.Document.Id,
                    processingResult.Document.Chunks,
                    cancellationToken);
            }

            if (options.ExtractInsights)
            {
                result.Insights = await _llmService.ExtractDocumentInsightsAsync(
                    processingResult.Document,
                    InsightExtractionType.All,
                    cancellationToken);

                // Zapisz kluczowe metadane (summary, keyPoints, tags, topics)
                try
                {
                    if (result.Insights is not null)
                    {
                        processingResult.Document.Metadata["summary"] = result.Insights.Summary;
                        processingResult.Document.Metadata["keyPoints"] = result.Insights.KeyPoints;
                        processingResult.Document.Metadata["topics"] = result.Insights.MainTopics;
                        processingResult.Document.Metadata["tags"] = result.Insights.SuggestedTags;
                        await _vectorStore.UpdateDocumentAsync(processingResult.Document, cancellationToken);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Nie udało się zaktualizować metadanych dokumentu insightami (text)");
                }
            }

            // Graph update for text ingestion
            try
            {
                await _graphDbService.AddDocumentNodeAsync(processingResult.Document, cancellationToken);
                foreach (var chunk in processingResult.Document.Chunks)
                {
                    await _graphDbService.AddChunkNodeAsync(
                        chunk.Id.ToString(),
                        processingResult.Document.Id.ToString(),
                        chunk.Content,
                        chunk.Metadata,
                        cancellationToken);
                }
                if (options.Metadata.TryGetValue("autoGraphLink", out var autoLinkObj)
                    && autoLinkObj is bool autoLinkEnabled
                    && autoLinkEnabled)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await AutoLinkDocumentInGraphAsync(processingResult.Document.Id, 0.6, cancellationToken);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Automatyczne linkowanie grafu nie powiodło się (text) dla dokumentu {DocumentId}", processingResult.Document.Id);
                        }
                    }, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Graf: nie udało się zaktualizować grafu (text) dla dokumentu {DocumentId}", processingResult.Document.Id);
            }

            stopwatch.Stop();
            result.ProcessingTime = stopwatch.Elapsed;
            result.Success = true;
            result.Message = $"Tekst '{title}' pomyślnie przetworzony";

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas ingestii tekstu: '{Title}'", title);
            
            return new DocumentIngestionResult
            {
                Success = false,
                Message = $"Błąd podczas przetwarzania tekstu: {ex.Message}",
                Errors = new List<string> { ex.Message },
                ProcessingTime = stopwatch.Elapsed
            };
        }
    }

    public async Task<DocumentIngestionResult> ReprocessDocumentAsync(
        Guid documentId,
        DocumentIngestionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new DocumentIngestionOptions();

        _logger.LogInformation("Rozpoczynanie ponownego przetwarzania dokumentu: {DocumentId}", documentId);

        // Get existing document
        var existingDocument = await _vectorStore.GetDocumentAsync(documentId, true, cancellationToken);
        if (existingDocument == null)
        {
            return new DocumentIngestionResult
            {
                Success = false,
                Message = "Dokument nie został znaleziony",
                Errors = new List<string> { "Dokument o podanym ID nie istnieje" }
            };
        }

        // Reprocess using document processor
        var result = await _documentProcessor.ReprocessDocumentAsync(existingDocument, options.ProcessingOptions, cancellationToken);
        
        if (!result.Success)
        {
            return new DocumentIngestionResult
            {
                Success = false,
                Message = result.Errors.FirstOrDefault() ?? "Błąd ponownego przetwarzania dokumentu",
                Errors = result.Errors
            };
        }

        // Update in vector store
        await _vectorStore.UpdateDocumentAsync(result.Document, cancellationToken);

        // Regenerate embeddings
        await _vectorStore.DeleteDocumentEmbeddingsAsync(documentId, cancellationToken);
        
        var embeddingsCount = await _vectorStore.StoreEmbeddingsAsync(
            documentId,
            result.Document.Chunks,
            cancellationToken);

        return new DocumentIngestionResult
        {
            DocumentId = documentId,
            Success = true,
            Message = "Dokument pomyślnie przetworzony ponownie",
            ProcessingResult = result,
            EmbeddingsGenerated = embeddingsCount
        };
    }

    public async Task<int> AutoLinkDocumentInGraphAsync(Guid documentId, double minConfidence = 0.6, CancellationToken cancellationToken = default)
    {
        var document = await _vectorStore.GetDocumentAsync(documentId, includeEmbeddings: false, cancellationToken);
        if (document is null || document.Chunks.Count < 2)
        {
            return 0;
        }

        var suggestions = await _llmService.ExtractGraphRelationshipsAsync(document, cancellationToken);
        var accepted = suggestions.Where(s => s.Confidence >= minConfidence).ToList();

        int created = 0;
        foreach (var s in accepted)
        {
            var props = new Dictionary<string, object>
            {
                ["description"] = s.Description ?? string.Empty,
                ["confidence"] = s.Confidence
            };
            var ok = await _graphDbService.CreateRelationshipAsync(s.FromChunkId, s.ToChunkId, s.RelationshipType, props, cancellationToken);
            if (ok) created++;
        }

        _logger.LogInformation("AutoLink: dokument {DocumentId}, dodane relacje: {Count}", documentId, created);
        return created;
    }

    public async Task<bool> DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Usuwanie dokumentu: {DocumentId}", documentId);
        var ok = await _vectorStore.DeleteDocumentAsync(documentId, cancellationToken);
        try
        {
            // Spróbuj też usunąć z grafu (best‑effort)
            await _graphDbService.DeleteDocumentAsync(documentId.ToString(), cancellationToken);
        }
        catch { }
        return ok;
    }

    public async Task<bool> VectorStoreDeleteChunkAsync(Guid embeddingId, CancellationToken cancellationToken = default)
    {
        return await _vectorStore.DeleteChunkAsync(embeddingId, cancellationToken);
    }

    public async Task<Models.Document?> GetDocumentAsync(Guid documentId, bool includeEmbeddings = false, CancellationToken cancellationToken = default)
    {
        return await _vectorStore.GetDocumentAsync(documentId, includeEmbeddings, cancellationToken);
    }

    public async Task<List<Models.Document>> GetDocumentsAsync(int skip = 0, int take = 100, CancellationToken cancellationToken = default)
    {
        return await _vectorStore.GetDocumentsAsync(skip, take, cancellationToken);
    }

    public async Task<SemanticSearchResult> SearchDocumentsAsync(
        string query,
        SearchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return await _semanticSearch.SearchAsync(query, options, cancellationToken);
    }

    public async Task<QueryAnalysisResult> AnalyzeQueryAsync(string userQuery, CancellationToken cancellationToken = default)
    {
        var analysis = await _semanticSearch.AnalyzeQueryAsync(userQuery, cancellationToken);
        var improvements = await _llmService.AnalyzeAndImproveQueryAsync(userQuery, cancellationToken);

        return new QueryAnalysisResult
        {
            Analysis = analysis,
            Suggestions = improvements,
            PredictedQuality = EstimatePredictedQuality(analysis, improvements),
            RecommendedSearchOptions = BuildRecommendedSearchOptions(analysis)
        };
    }

    public async Task<RAGSystemStatistics> GetSystemStatisticsAsync(CancellationToken cancellationToken = default)
    {
        var vectorStats = await _vectorStore.GetStatisticsAsync(cancellationToken);
        
        return new RAGSystemStatistics
        {
            VectorStore = vectorStats,
            LLM = new LLMStatistics
            {
                TotalQueries = _totalQueries,
                AverageResponseTime = _responseTimeHistory.Any() ? _responseTimeHistory.Average() : 0,
                QueryTypes = new Dictionary<string, int>(_queryTypeStats)
            },
            Search = new SearchStatistics
            {
                TotalSearches = _totalQueries,
                AverageSearchTime = _responseTimeHistory.Any() ? _responseTimeHistory.Average() / 2 : 0,
                SearchTypes = new Dictionary<string, int>(_queryTypeStats)
            },
            Usage = new UsageStatistics
            {
                TotalQueries = _totalQueries,
                SystemStartTime = _systemStartTime,
                DocumentsProcessed = vectorStats.TotalDocuments
            }
        };
    }

    public async Task<RAGSystemHealth> GetSystemHealthAsync(CancellationToken cancellationToken = default)
    {
        var dbHealth = await _vectorStore.GetHealthStatusAsync(cancellationToken);
        var llmHealth = await _llmService.CheckModelHealthAsync(cancellationToken);
        var embeddingHealth = await CheckEmbeddingServiceHealth(cancellationToken);

        var health = new RAGSystemHealth
        {
            DatabaseHealth = dbHealth,
            LLMHealth = llmHealth,
            EmbeddingHealth = embeddingHealth,
            Uptime = DateTime.UtcNow - _systemStartTime
        };

        // Determine overall status
        if (!dbHealth.IsConnected || !llmHealth.IsAvailable || !embeddingHealth.IsAvailable)
        {
            health.OverallStatus = HealthStatus.Critical;
        }
        else if (dbHealth.Issues.Any() || llmHealth.Issues.Any() || embeddingHealth.Issues.Any())
        {
            health.OverallStatus = HealthStatus.Warning;
        }
        else
        {
            health.OverallStatus = HealthStatus.Healthy;
        }

        return health;
    }

    public async Task<RAGExportResult> ExportSystemDataAsync(RAGExportOptions? exportOptions = null, CancellationToken cancellationToken = default)
    {
        exportOptions ??= new RAGExportOptions();
        var stopwatch = Stopwatch.StartNew();

        _logger.LogInformation("Rozpoczynanie eksportu danych systemu RAG w formacie {Format}", exportOptions.Format);

        try
        {
            var exportData = new Dictionary<string, object>();

            if (exportOptions.IncludeDocuments)
            {
                var documents = await GetDocumentsAsync(0, int.MaxValue, cancellationToken);
                exportData["documents"] = documents;
            }

            if (exportOptions.IncludeStatistics)
            {
                var stats = await GetSystemStatisticsAsync(cancellationToken);
                exportData["statistics"] = stats;
            }

            // Serialize and save
            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            var fileName = $"rag_export_{timestamp}.{exportOptions.Format.ToString().ToLower()}";
            var filePath = Path.Combine(Path.GetTempPath(), fileName);

            switch (exportOptions.Format)
            {
                case ExportFormat.JSON:
                    var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
                    var jsonContent = JsonSerializer.Serialize(exportData, jsonOptions);
                    await File.WriteAllTextAsync(filePath, jsonContent, cancellationToken);
                    break;

                default:
                    throw new NotSupportedException($"Format eksportu {exportOptions.Format} nie jest obecnie obsługiwany");
            }

            stopwatch.Stop();

            var fileInfo = new FileInfo(filePath);

            return new RAGExportResult
            {
                Success = true,
                ExportFilePath = filePath,
                SizeBytes = fileInfo.Length,
                DocumentCount = exportOptions.IncludeDocuments ? (exportData.ContainsKey("documents") ? ((List<Models.Document>)exportData["documents"]).Count : 0) : 0,
                ExportTime = stopwatch.Elapsed
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas eksportu danych systemu RAG");
            
            return new RAGExportResult
            {
                Success = false,
                Errors = new List<string> { ex.Message },
                ExportTime = stopwatch.Elapsed
            };
        }
    }

    public async Task<RAGImportResult> ImportSystemDataAsync(RAGImportData importData, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();

        _logger.LogInformation("Rozpoczynanie importu danych z pliku: {FilePath}", importData.FilePath);

        try
        {
            if (!File.Exists(importData.FilePath))
            {
                return new RAGImportResult
                {
                    Success = false,
                    Errors = new List<string> { "Plik importu nie istnieje" }
                };
            }

            var content = await File.ReadAllTextAsync(importData.FilePath, cancellationToken);
            var importedData = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(content);

            var result = new RAGImportResult();

            if (importedData?.ContainsKey("documents") == true)
            {
                var documentsJson = importedData["documents"].GetRawText();
                var documents = JsonSerializer.Deserialize<List<Models.Document>>(documentsJson);

                if (documents != null)
                {
                    foreach (var document in documents)
                    {
                        try
                        {
                            await _vectorStore.StoreDocumentAsync(document, cancellationToken);
                            result.DocumentsImported++;

                            if (document.Chunks.Any())
                            {
                                var embeddingCount = await _vectorStore.StoreEmbeddingsAsync(document.Id, document.Chunks, cancellationToken);
                                result.EmbeddingsImported += embeddingCount;
                            }
                        }
                        catch (Exception ex)
                        {
                            result.Errors.Add($"Błąd importu dokumentu {document.Title}: {ex.Message}");
                        }
                    }
                }
            }

            stopwatch.Stop();
            result.ImportTime = stopwatch.Elapsed;
            result.Success = result.DocumentsImported > 0 || !result.Errors.Any();

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas importu danych");
            
            return new RAGImportResult
            {
                Success = false,
                Errors = new List<string> { ex.Message },
                ImportTime = stopwatch.Elapsed
            };
        }
    }

    #region Private Methods

    private static double CalculateOverallConfidence(SemanticSearchResult searchResults, LLMResponse llmResponse)
    {
        if (!searchResults.Results.Any())
            return 0.1;

        var searchConfidence = searchResults.Results.Average(r => r.SimilarityScore);
        var llmConfidence = llmResponse.Confidence;
        var sourceCountFactor = Math.Min(searchResults.Results.Count / 5.0, 1.0);

        return (searchConfidence * 0.4 + llmConfidence * 0.4 + sourceCountFactor * 0.2);
    }

    private static void UpdateStatistics(string query, TimeSpan responseTime, RAGMode mode)
    {
        _totalQueries++;
        _responseTimeHistory.Add(responseTime.TotalMilliseconds);
        
        // Keep only last 1000 response times
        if (_responseTimeHistory.Count > 1000)
        {
            _responseTimeHistory.RemoveAt(0);
        }

        var queryType = mode.ToString();
        _queryTypeStats[queryType] = _queryTypeStats.GetValueOrDefault(queryType, 0) + 1;
    }

    private async Task<ServiceHealthStatus> CheckEmbeddingServiceHealth(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var status = new ServiceHealthStatus { LastChecked = DateTime.UtcNow };

        try
        {
            // Test simple embedding generation
            await _embeddingService.GenerateEmbeddingAsync("test", cancellationToken);
            status.IsAvailable = true;
        }
        catch (Exception ex)
        {
            status.IsAvailable = false;
            status.Issues.Add($"Embedding service error: {ex.Message}");
        }

        stopwatch.Stop();
        status.ResponseTime = stopwatch.Elapsed;

        return status;
    }

    private static double EstimatePredictedQuality(QueryAnalysis analysis, QueryImprovementSuggestion improvements)
    {
        var baseQuality = analysis.Complexity switch
        {
            QueryComplexity.Simple => 0.8,
            QueryComplexity.Medium => 0.7,
            QueryComplexity.Complex => 0.6,
            QueryComplexity.VeryComplex => 0.5,
            _ => 0.6
        };

        var improvementBonus = improvements.ExpectedImprovement * 0.2;
        return Math.Min(baseQuality + improvementBonus, 1.0);
    }

    private static SearchOptions BuildRecommendedSearchOptions(QueryAnalysis analysis)
    {
        var options = new SearchOptions();

        // Adjust similarity threshold based on complexity
        options.SimilarityThreshold = analysis.Complexity switch
        {
            QueryComplexity.Simple => 0.75,
            QueryComplexity.Medium => 0.70,
            QueryComplexity.Complex => 0.65,
            QueryComplexity.VeryComplex => 0.60,
            _ => 0.70
        };

        // Adjust max results based on query type
        if (analysis.Intents.Contains(QueryIntent.Comparison))
        {
            options.MaxResults = 15;
        }
        else if (analysis.Intents.Contains(QueryIntent.Question))
        {
            options.MaxResults = 8;
        }

        return options;
    }

    #endregion
}
