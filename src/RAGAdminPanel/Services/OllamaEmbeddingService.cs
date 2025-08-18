using System.Net.Http.Json;

namespace RAGAdminPanel.Services;

public class OllamaEmbeddingService : IEmbeddingService
{
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;
    private readonly HttpClient _httpClient;
    private readonly ILogger<OllamaEmbeddingService> _logger;

    public OllamaEmbeddingService(
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService,
        HttpClient httpClient,
        ILogger<OllamaEmbeddingService> logger)
    {
        _configManager = configManager;
        _notificationService = notificationService;
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ReadOnlyMemory<float>?> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default)
    {
        var list = await GenerateEmbeddingsAsync(new List<string> { text }, cancellationToken);
        return list.Count > 0 ? list[0] : null;
    }

    private sealed record EmbeddingRequest(string Model, string Input);
    private sealed record EmbeddingResponse(List<List<double>> Data);

    public async Task<IList<ReadOnlyMemory<float>>> GenerateEmbeddingsAsync(IList<string> texts, CancellationToken cancellationToken = default)
    {
        try
        {
            var config = await _configManager.GetValidatedProviderConfigAsync("ollama", "generowanie embeddings", cancellationToken);
            var url = new Uri(new Uri(config.BaseUrl.TrimEnd('/') + "/"), "embeddings");
            var results = new List<ReadOnlyMemory<float>>();

            foreach (var text in texts)
            {
                var req = new EmbeddingRequest(config.EmbeddingModel, text);
                using var resp = await _httpClient.PostAsJsonAsync(url, req, cancellationToken);
                resp.EnsureSuccessStatusCode();
                var payload = await resp.Content.ReadFromJsonAsync<EmbeddingResponse>(cancellationToken: cancellationToken);
                var vec = payload?.Data?.FirstOrDefault();
                if (vec is null) { results.Add(ReadOnlyMemory<float>.Empty); continue; }
                var floats = vec.Select(v => (float)v).ToArray();
                results.Add(new ReadOnlyMemory<float>(floats));
            }

            return results;
        }
        catch (ApiKeyException)
        {
            await _notificationService.NotifyMissingApiKeyAsync("ollama", "generowanie embeddings", cancellationToken);
            throw;
        }
        catch (ProviderConfigurationException)
        {
            await _notificationService.NotifyInvalidProviderConfigAsync("ollama", "nieprawidłowa konfiguracja", cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas generowania Ollama embeddings");
            
            var validation = await _notificationService.ValidateProviderAsync("ollama", cancellationToken);
            if (!validation.IsValid)
            {
                await _notificationService.NotifyInvalidProviderConfigAsync("ollama", string.Join(", ", validation.Issues), cancellationToken);
            }
            
            throw;
        }
    }

    public EmbeddingProviderInfo GetProviderInfo()
    {
        var config = _configManager.GetProviderConfigAsync("ollama").GetAwaiter().GetResult();
        return new EmbeddingProviderInfo(
            Name: "Ollama",
            ModelName: config.EmbeddingModel,
            Dimensions: 1536, // wiele modeli embed ma 768/1024/3072 – normalizujemy w VectorStore
            IsLocal: true,
            Description: "Ollama embeddings przez lokalne API (OpenAI‑compatible)"
        );
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var config = await _configManager.GetProviderConfigAsync("ollama", cancellationToken);
            return config.HasBaseUrl;
        }
        catch
        {
            return false;
        }
    }
}


