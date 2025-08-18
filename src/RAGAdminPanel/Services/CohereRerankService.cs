using RAGAdminPanel.Models;
using System.Text.Json;
using System.Text;

namespace RAGAdminPanel.Services;

public class CohereRerankService : ICohereRerankService
{
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;
    private readonly HttpClient _httpClient;
    private readonly ILogger<CohereRerankService> _logger;

    public CohereRerankService(
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService,
        HttpClient httpClient,
        ILogger<CohereRerankService> logger)
    {
        _configManager = configManager;
        _notificationService = notificationService;
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<List<SemanticSearchChunk>> RerankAsync(
        string query,
        List<SemanticSearchChunk> chunks,
        CohereRerankOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new CohereRerankOptions();
        
        try
        {
            var config = await _configManager.GetValidatedProviderConfigAsync("cohere", "reranking", cancellationToken);
            
            // Konfiguruj HttpClient z aktualną konfiguracją
            _httpClient.BaseAddress = new Uri(config.BaseUrl);
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {config.ApiKey}");
            
            // Przygotuj dokumenty do reranking
            var documents = chunks.Select(c => c.Content).ToList();
            
            var request = new
            {
                model = options.Model ?? config.RerankModel,
                query = query,
                documents = documents,
                top_n = Math.Min(options.TopN, chunks.Count),
                max_tokens_per_doc = options.MaxTokensPerDoc,
                return_documents = options.ReturnDocuments
            };

            var json = JsonSerializer.Serialize(request);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync("/v2/rerank", content, cancellationToken);
            response.EnsureSuccessStatusCode();

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            return ParseRerankingResponse(responseJson, chunks);
        }
        catch (ApiKeyException)
        {
            await _notificationService.NotifyMissingApiKeyAsync("cohere", "reranking", cancellationToken);
            return chunks; // Return original order on error
        }
        catch (ProviderConfigurationException)
        {
            await _notificationService.NotifyInvalidProviderConfigAsync("cohere", "nieprawidłowa konfiguracja", cancellationToken);
            return chunks; // Return original order on error
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reranking with Cohere for query: {Query}", query);
            
            var validation = await _notificationService.ValidateProviderAsync("cohere", cancellationToken);
            if (!validation.IsValid)
            {
                await _notificationService.NotifyInvalidProviderConfigAsync("cohere", string.Join(", ", validation.Issues), cancellationToken);
            }
            
            return chunks; // Return original order on error
        }
    }

    private List<SemanticSearchChunk> ParseRerankingResponse(string responseJson, List<SemanticSearchChunk> originalChunks)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            var results = doc.RootElement.GetProperty("results");

            var rankedChunks = new List<SemanticSearchChunk>();

            foreach (var result in results.EnumerateArray())
            {
                var index = result.GetProperty("index").GetInt32();
                var relevanceScore = result.GetProperty("relevance_score").GetDouble();

                if (index >= 0 && index < originalChunks.Count)
                {
                    var chunk = originalChunks[index];
                    chunk.LLMRelevanceScore = relevanceScore;
                    chunk.SearchMetadata["cohere_rerank_score"] = relevanceScore;
                    rankedChunks.Add(chunk);
                }
            }

            return rankedChunks;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error parsing Cohere reranking response");
            return originalChunks;
        }
    }

    public CohereRerankProviderInfo GetProviderInfo()
    {
        var config = _configManager.GetProviderConfigAsync("cohere").GetAwaiter().GetResult();
        return new CohereRerankProviderInfo
        {
            ProviderName = "Cohere",
            ModelName = config.RerankModel,
            MaxDocuments = 1000,
            MaxTokensPerDoc = 4096,
            CostPerSearch = GetModelCost(config.RerankModel),
            SupportsMultilingualQueries = true
        };
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var config = await _configManager.GetProviderConfigAsync("cohere", cancellationToken);
            return config.HasApiKey;
        }
        catch
        {
            return false;
        }
    }

    private static decimal GetModelCost(string model) => model switch
    {
        "rerank-v3.5" => 1.00m, // $1 per 1000 searches
        "rerank-v3" => 1.00m,
        "rerank-english-v3.0" => 1.00m,
        "rerank-multilingual-v3.0" => 1.00m,
        _ => 1.00m
    };
}
