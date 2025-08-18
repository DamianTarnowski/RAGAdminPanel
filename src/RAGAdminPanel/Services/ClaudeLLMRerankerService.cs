using RAGAdminPanel.Models;
using System.Text.Json;
using System.Text;

namespace RAGAdminPanel.Services;

public class ClaudeLLMRerankerService : ILLMRerankerService
{
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;
    private readonly HttpClient _httpClient;
    private readonly ILogger<ClaudeLLMRerankerService> _logger;

    public ClaudeLLMRerankerService(
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService,
        HttpClient httpClient,
        ILogger<ClaudeLLMRerankerService> logger)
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
            var config = await _configManager.GetValidatedProviderConfigAsync("anthropic", "reranking", cancellationToken);
            
            // Konfiguruj HttpClient z aktualną konfiguracją
            _httpClient.BaseAddress = new Uri(config.BaseUrl);
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("x-api-key", config.ApiKey);
            _httpClient.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
            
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
            await _notificationService.NotifyMissingApiKeyAsync("anthropic", "reranking", cancellationToken);
            return chunks; // Return original order on error
        }
        catch (ProviderConfigurationException)
        {
            await _notificationService.NotifyInvalidProviderConfigAsync("anthropic", "nieprawidłowa konfiguracja", cancellationToken);
            return chunks; // Return original order on error
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reranking with Claude LLM for query: {Query}", query);
            
            var validation = await _notificationService.ValidateProviderAsync("anthropic", cancellationToken);
            if (!validation.IsValid)
            {
                await _notificationService.NotifyInvalidProviderConfigAsync("anthropic", string.Join(", ", validation.Issues), cancellationToken);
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

        var config = await _configManager.GetValidatedProviderConfigAsync("anthropic", "reranking", cancellationToken);
        
        var request = new Dictionary<string, object>
        {
            ["model"] = config.ChatModel,
            ["messages"] = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };
        if (options.Temperature.HasValue)
        {
            request["temperature"] = options.Temperature.Value;
        }

        var json = JsonSerializer.Serialize(request);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await _httpClient.PostAsync("/v1/messages", content, cancellationToken);
        response.EnsureSuccessStatusCode();

        var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParseRerankingResponse(responseJson, chunks);
    }

    private static string BuildSystemPrompt(bool includeReasoning)
    {
        var basePrompt = @"Jesteś ekspertem w ocenie relevancji dokumentów względem zapytań użytkownika. 
Analizujesz dokumenty pod kątem ich przydatności w odpowiedzi na zapytanie.

Oceń każdy dokument w skali 0-10 (gdzie 10 = maksymalnie relevantny) i zwróć wyniki w JSON:
{
  ""rankings"": [
    {
      ""document_id"": ""doc_1"",
      ""relevance_score"": 8.5" + (includeReasoning ? @",
      ""reasoning"": ""Uzasadnienie oceny w 1-2 zdaniach""" : "") + @"
    }
  ]
}

Kryteria oceny:
- Bezpośrednia odpowiedź na zapytanie
- Kompletność i jakość informacji
- Kontekstowa relevancja
- Precyzja dopasowania treści";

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
                .GetProperty("content")[0]
                .GetProperty("text")
                .GetString();

            if (string.IsNullOrEmpty(content))
                return originalChunks;

            // Try to extract JSON from Claude's response (it might have extra text)
            var jsonStart = content.IndexOf('{');
            var jsonEnd = content.LastIndexOf('}');
            if (jsonStart >= 0 && jsonEnd > jsonStart)
            {
                var jsonContent = content.Substring(jsonStart, jsonEnd - jsonStart + 1);
                using var resultDoc = JsonDocument.Parse(jsonContent);
                var rankings = resultDoc.RootElement.GetProperty("rankings");

                var rankedChunks = new List<SemanticSearchChunk>();

                foreach (var ranking in rankings.EnumerateArray())
                {
                    var docId = ranking.GetProperty("document_id").GetString();
                    var score = ranking.GetProperty("relevance_score").GetDouble();
                    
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

            return originalChunks;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error parsing Claude reranking response");
            return originalChunks;
        }
    }

    public LLMRerankerProviderInfo GetProviderInfo()
    {
        var config = _configManager.GetProviderConfigAsync("anthropic").GetAwaiter().GetResult();
        return new LLMRerankerProviderInfo
        {
            ProviderName = "Anthropic Claude",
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
            var config = await _configManager.GetProviderConfigAsync("anthropic", cancellationToken);
            return config.HasApiKey;
        }
        catch
        {
            return false;
        }
    }

    private static int GetModelContextTokens(string model) => model switch
    {
        "claude-3.7-sonnet" => 200000,
        "claude-3.5-sonnet" => 200000,
        "claude-3-opus" => 200000,
        "claude-3-haiku" => 200000,
        _ => 200000
    };

    private static decimal GetModelInputCost(string model) => model switch
    {
        "claude-3.7-sonnet" => 3.00m,
        "claude-3.5-sonnet" => 3.00m,
        "claude-3-opus" => 15.00m,
        "claude-3-haiku" => 0.25m,
        _ => 3.00m
    };

    private static decimal GetModelOutputCost(string model) => model switch
    {
        "claude-3.7-sonnet" => 15.00m,
        "claude-3.5-sonnet" => 15.00m,
        "claude-3-opus" => 75.00m,
        "claude-3-haiku" => 1.25m,
        _ => 15.00m
    };
}
