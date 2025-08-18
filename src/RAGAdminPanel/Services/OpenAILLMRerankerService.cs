using RAGAdminPanel.Models;
using System.Text.Json;
using System.Text;

namespace RAGAdminPanel.Services;

public class OpenAILLMRerankerService : ILLMRerankerService
{
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;
    private readonly HttpClient _httpClient;
    private readonly ILogger<OpenAILLMRerankerService> _logger;

    public OpenAILLMRerankerService(
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService,
        HttpClient httpClient,
        ILogger<OpenAILLMRerankerService> logger)
    {
        _configManager = configManager;
        _notificationService = notificationService;
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<List<SemanticSearchChunk>> RerankAsync(
        string query,
        List<SemanticSearchChunk> chunks,
        LLMRerankingOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new LLMRerankingOptions();
        
        try
        {
            var config = await _configManager.GetValidatedProviderConfigAsync("openai", "reranking", cancellationToken);
            
            // Konfiguruj HttpClient z aktualną konfiguracją
            _httpClient.BaseAddress = new Uri(config.BaseUrl);
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {config.ApiKey}");
            
            if (options.UseBatchProcessing && chunks.Count > options.BatchSize)
            {
                return await ProcessInBatches(query, chunks, options, cancellationToken);
            }
            else
            {
                return await ProcessSingleBatch(query, chunks, options, cancellationToken);
            }
        }
        catch (ApiKeyException)
        {
            await _notificationService.NotifyMissingApiKeyAsync("openai", "reranking", cancellationToken);
            return chunks; // Return original order on error
        }
        catch (ProviderConfigurationException)
        {
            await _notificationService.NotifyInvalidProviderConfigAsync("openai", "nieprawidłowa konfiguracja", cancellationToken);
            return chunks; // Return original order on error
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reranking with OpenAI LLM for query: {Query}", query);
            
            var validation = await _notificationService.ValidateProviderAsync("openai", cancellationToken);
            if (!validation.IsValid)
            {
                await _notificationService.NotifyInvalidProviderConfigAsync("openai", string.Join(", ", validation.Issues), cancellationToken);
            }
            
            return chunks; // Return original order on error
        }
    }

    private async Task<List<SemanticSearchChunk>> ProcessInBatches(
        string query,
        List<SemanticSearchChunk> chunks,
        LLMRerankingOptions options,
        CancellationToken cancellationToken)
    {
        var results = new List<SemanticSearchChunk>();
        
        for (int i = 0; i < chunks.Count; i += options.BatchSize)
        {
            var batch = chunks.Skip(i).Take(options.BatchSize).ToList();
            var batchResults = await ProcessSingleBatch(query, batch, options, cancellationToken);
            results.AddRange(batchResults);
        }

        // Final sort by relevance score
        return results
            .OrderByDescending(c => c.LLMRelevanceScore ?? c.Similarity)
            .Take(options.MaxResults)
            .ToList();
    }

    private async Task<List<SemanticSearchChunk>> ProcessSingleBatch(
        string query,
        List<SemanticSearchChunk> chunks,
        LLMRerankingOptions options,
        CancellationToken cancellationToken)
    {
        var systemPrompt = BuildSystemPrompt(options.IncludeReasoning);
        var userPrompt = BuildUserPrompt(query, chunks);

        var config = await _configManager.GetValidatedProviderConfigAsync("openai", "reranking", cancellationToken);
        
        var request = new Dictionary<string, object>
        {
            ["model"] = config.ChatModel,
            ["messages"] = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            },
            ["response_format"] = new { type = "json_object" }
        };
        if (options.Temperature.HasValue)
        {
            request["temperature"] = options.Temperature.Value;
        }

        var json = JsonSerializer.Serialize(request);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await _httpClient.PostAsync("/chat/completions", content, cancellationToken);
        response.EnsureSuccessStatusCode();

        var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParseRerankingResponse(responseJson, chunks);
    }

    private static string BuildSystemPrompt(bool includeReasoning)
    {
        var basePrompt = @"Jesteś ekspertem w ocenie relevancji dokumentów względem zapytań użytkownika. 
Twoim zadaniem jest ocena i ponowne uszeregowanie dokumentów według ich relevancji.

Oceń każdy dokument w skali 0-10 (gdzie 10 = maksymalnie relevantny) i zwróć wyniki w formacie JSON:
{
  ""rankings"": [
    {
      ""document_id"": ""doc_1"",
      ""relevance_score"": 8.5" + (includeReasoning ? @",
      ""reasoning"": ""Krótkie uzasadnienie oceny""" : "") + @"
    }
  ]
}

Kryteria oceny:
- Bezpośrednie dopasowanie do zapytania
- Kompletność informacji
- Jakość i szczegółowość treści
- Kontekstowa relevancja";

        return basePrompt;
    }

    private static string BuildUserPrompt(string query, List<SemanticSearchChunk> chunks)
    {
        var prompt = new StringBuilder();
        prompt.AppendLine($"ZAPYTANIE: {query}");
        prompt.AppendLine();
        prompt.AppendLine("DOKUMENTY DO OCENY:");
        
        for (int i = 0; i < chunks.Count; i++)
        {
            prompt.AppendLine($"doc_{i + 1}: {chunks[i].Content}");
            prompt.AppendLine();
        }

        return prompt.ToString();
    }

    private List<SemanticSearchChunk> ParseRerankingResponse(string responseJson, List<SemanticSearchChunk> originalChunks)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();

            if (string.IsNullOrEmpty(content))
                return originalChunks;

            using var resultDoc = JsonDocument.Parse(content);
            var rankings = resultDoc.RootElement.GetProperty("rankings");

            var rankedChunks = new List<SemanticSearchChunk>();

            foreach (var ranking in rankings.EnumerateArray())
            {
                var docId = ranking.GetProperty("document_id").GetString();
                var score = ranking.GetProperty("relevance_score").GetDouble();
                
                // Parse document index from doc_X format
                if (docId?.StartsWith("doc_") == true && 
                    int.TryParse(docId.Substring(4), out int index) && 
                    index > 0 && index <= originalChunks.Count)
                {
                    var chunk = originalChunks[index - 1];
                    chunk.LLMRelevanceScore = score;
                    
                    if (ranking.TryGetProperty("reasoning", out var reasoningElement))
                    {
                        chunk.LLMReasoning = reasoningElement.GetString();
                    }
                    
                    rankedChunks.Add(chunk);
                }
            }

            return rankedChunks.OrderByDescending(c => c.LLMRelevanceScore ?? 0).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error parsing LLM reranking response");
            return originalChunks;
        }
    }

    public LLMRerankerProviderInfo GetProviderInfo()
    {
        var config = _configManager.GetProviderConfigAsync("openai").GetAwaiter().GetResult();
        return new LLMRerankerProviderInfo
        {
            ProviderName = "OpenAI",
            ModelName = config.ChatModel,
            MaxContextTokens = GetModelContextTokens(config.ChatModel),
            CostPer1MInputTokens = GetModelInputCost(config.ChatModel),
            CostPer1MOutputTokens = GetModelOutputCost(config.ChatModel),
            SupportsBatchProcessing = true
        };
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var config = await _configManager.GetProviderConfigAsync("openai", cancellationToken);
            return config.HasApiKey;
        }
        catch
        {
            return false;
        }
    }

    private static int GetModelContextTokens(string model) => model switch
    {
        "gpt-4o" => 128000,
        "gpt-4o-mini" => 128000,
        "gpt-4-turbo" => 128000,
        "gpt-4" => 8192,
        "gpt-3.5-turbo" => 16385,
        _ => 8192
    };

    private static decimal GetModelInputCost(string model) => model switch
    {
        "gpt-4o" => 2.50m,
        "gpt-4o-mini" => 0.15m,
        "gpt-4-turbo" => 10.00m,
        "gpt-4" => 30.00m,
        "gpt-3.5-turbo" => 1.00m,
        _ => 10.00m
    };

    private static decimal GetModelOutputCost(string model) => model switch
    {
        "gpt-4o" => 10.00m,
        "gpt-4o-mini" => 0.60m,
        "gpt-4-turbo" => 30.00m,
        "gpt-4" => 60.00m,
        "gpt-3.5-turbo" => 2.00m,
        _ => 30.00m
    };
}
