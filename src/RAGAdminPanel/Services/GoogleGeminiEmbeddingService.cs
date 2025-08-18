using System.Text.Json;
using System.Text;

namespace RAGAdminPanel.Services;

public class GoogleGeminiEmbeddingService : IEmbeddingService
{
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;
    private readonly HttpClient _httpClient;
    private readonly ILogger<GoogleGeminiEmbeddingService> _logger;

    public GoogleGeminiEmbeddingService(
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService,
        HttpClient httpClient,
        ILogger<GoogleGeminiEmbeddingService> logger)
    {
        _configManager = configManager;
        _notificationService = notificationService;
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ReadOnlyMemory<float>?> GenerateEmbeddingAsync(
        string text, 
        CancellationToken cancellationToken = default)
    {
        try
        {
            var request = new
            {
                content = new
                {
                    parts = new[]
                    {
                        new { text = text }
                    }
                },
                taskType = "RETRIEVAL_DOCUMENT",
                outputDimensionality = 768 // Możemy ustawić mniejszy rozmiar dla oszczędności
            };

            var json = JsonSerializer.Serialize(request);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var config = await _configManager.GetValidatedProviderConfigAsync("googlegemini", "generowanie embeddings", cancellationToken);
            var url = $"/models/{config.EmbeddingModel}:embedContent?key={config.ApiKey}";
            var response = await _httpClient.PostAsync(url, content, cancellationToken);
            response.EnsureSuccessStatusCode();

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(responseJson);

            var values = doc.RootElement
                .GetProperty("embedding")
                .GetProperty("values");

            var embeddingArray = new float[values.GetArrayLength()];
            for (int i = 0; i < embeddingArray.Length; i++)
            {
                embeddingArray[i] = values[i].GetSingle();
            }

            return new ReadOnlyMemory<float>(embeddingArray);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating Google Gemini embedding for text: {Text}", text);
            return null;
        }
    }

    public EmbeddingProviderInfo GetProviderInfo()
    {
        return new EmbeddingProviderInfo(
            Name: "Google Gemini",
            ModelName: "gemini-embedding-001",
            Dimensions: 768,
            IsLocal: false,
            Description: "Google gemini-embedding-001 - $0.15/1M tokens, 768 dimensions, multilingual support"
        );
    }

    public async Task<IList<ReadOnlyMemory<float>>> GenerateEmbeddingsAsync(IList<string> texts, CancellationToken cancellationToken = default)
    {
        var results = new List<ReadOnlyMemory<float>>();
        
        foreach (var text in texts)
        {
            var embedding = await GenerateEmbeddingAsync(text, cancellationToken);
            if (embedding.HasValue)
            {
                results.Add(embedding.Value);
            }
        }
        
        return results;
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var config = await _configManager.GetProviderConfigAsync("googlegemini", cancellationToken);
            return config.HasApiKey;
        }
        catch
        {
            return false;
        }
    }
}
