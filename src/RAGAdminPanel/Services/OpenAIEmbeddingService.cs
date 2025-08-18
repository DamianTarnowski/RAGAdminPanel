using System.Text.Json;
using System.Text;

namespace RAGAdminPanel.Services;

public class OpenAIEmbeddingService : IEmbeddingService
{
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;
    private readonly HttpClient _httpClient;
    private readonly ILogger<OpenAIEmbeddingService> _logger;
    private string? _lastModelUsed;

    public OpenAIEmbeddingService(
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService,
        HttpClient httpClient,
        ILogger<OpenAIEmbeddingService> logger)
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
            // Użyj walidowanej konfiguracji z ConfigurationManager
            var config = await _configManager.GetValidatedProviderConfigAsync("openai", "generowanie embeddings", cancellationToken);

            // Skonfiguruj HttpClient z aktualną konfiguracją
            _httpClient.DefaultRequestHeaders.Authorization = 
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", config.ApiKey);

            var model = config.EmbeddingModel;
            var supportsDimensionsParam = model.StartsWith("text-embedding-3");
            var requestedDimensions = config.EmbeddingDimensions > 0 ? config.EmbeddingDimensions : GetModelDimensions(model);
            if (requestedDimensions > 1536)
            {
                requestedDimensions = 1536;
            }

            object request = supportsDimensionsParam
                ? new { input = text, model, encoding_format = "float", dimensions = requestedDimensions }
                : new { input = text, model, encoding_format = "float" };

            var json = JsonSerializer.Serialize(request);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            // Użyj BaseUrl z konfiguracji
            var url = BuildEmbeddingsUrl(config.BaseUrl);
            
            _logger.LogInformation("[OpenAIEmb] Request: model={Model}, dims={Dims}, textLen={Len}", 
                model, requestedDimensions, text.Length);

            var response = await _httpClient.PostAsync(url, content, cancellationToken);
            
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
                var errorMessage = TryExtractOpenAIErrorMessage(errorContent) ?? errorContent;
                
                // Sprawdź czy to błąd autoryzacji - wyślij notyfikację
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    await _notificationService.NotifyMissingApiKeyAsync("openai", "generowanie embeddings", cancellationToken);
                    throw new ApiKeyException("openai", "generowanie embeddings");
                }

                _logger.LogError("[OpenAIEmb] HTTP {StatusCode}: {Error}", response.StatusCode, errorMessage);
                throw new InvalidOperationException($"OpenAI embeddings error ({response.StatusCode}): {errorMessage}");
            }

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(responseJson);

            var embeddings = doc.RootElement
                .GetProperty("data")[0]
                .GetProperty("embedding");

            var embeddingArray = new float[embeddings.GetArrayLength()];
            for (int i = 0; i < embeddingArray.Length; i++)
            {
                embeddingArray[i] = embeddings[i].GetSingle();
            }

            _lastModelUsed = model;
            _logger.LogInformation("[OpenAIEmb] Success: dims={Dims}, vectorLen={VecLen}", requestedDimensions, embeddingArray.Length);
            return new ReadOnlyMemory<float>(embeddingArray);
        }
        catch (ApiKeyException)
        {
            // ApiKeyException już ma user-friendly message - przekaż dalej
            await _notificationService.NotifyMissingApiKeyAsync("openai", "generowanie embeddings", cancellationToken);
            throw;
        }
        catch (ProviderConfigurationException)
        {
            // ProviderConfigurationException ma szczegóły o problemach konfiguracji
            await _notificationService.NotifyInvalidProviderConfigAsync("openai", "nieprawidłowa konfiguracja", cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[OpenAIEmb] Unexpected error");
            
            // Sprawdź czy to może być problem z konfiguracją
            var validation = await _notificationService.ValidateProviderAsync("openai", cancellationToken);
            if (!validation.IsValid)
            {
                await _notificationService.NotifyInvalidProviderConfigAsync("openai", string.Join(", ", validation.Issues), cancellationToken);
            }
            
            throw;
        }
    }

    public EmbeddingProviderInfo GetProviderInfo()
    {
        // Pobierz konfigurację synchronicznie dla prostej metody GetProviderInfo
        var config = _configManager.GetProviderConfigAsync("openai").GetAwaiter().GetResult();
        var model = _lastModelUsed ?? config.EmbeddingModel;
        var baseDims = GetModelDimensions(model);
        var effectiveDims = model.StartsWith("text-embedding-3")
            ? Math.Min(config.EmbeddingDimensions > 0 ? config.EmbeddingDimensions : baseDims, 1536)
            : baseDims;

        return new EmbeddingProviderInfo(
            Name: "OpenAI",
            ModelName: model,
            Dimensions: effectiveDims,
            IsLocal: false,
            Description: $"OpenAI {model} - ${GetModelCost(model)}/1M tokens, {effectiveDims} dimensions"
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
            var config = await _configManager.GetProviderConfigAsync("openai", cancellationToken);
            return config.HasApiKey;
        }
        catch
        {
            return false;
        }
    }

    private static int GetModelDimensions(string model) => model switch
    {
        "text-embedding-3-small" => 1536,
        "text-embedding-3-large" => 3072,
        "text-embedding-ada-002" => 1536,
        _ => 1536
    };

    private static decimal GetModelCost(string model) => model switch
    {
        "text-embedding-3-small" => 0.02m,
        "text-embedding-3-large" => 0.13m,
        "text-embedding-ada-002" => 0.10m,
        _ => 0.10m
    };

    private static string? TryExtractOpenAIErrorMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var err))
            {
                if (err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                {
                    return msg.GetString();
                }
                return err.ToString();
            }
        }
        catch { }
        return null;
    }

    private static string BuildEmbeddingsUrl(string baseUrl)
    {
        // Zachowaj segment ścieżki bazowej (np. /v1). Używaj względnej ścieżki bez wiodącego '/'.
        var uri = new Uri(baseUrl.TrimEnd('/') + "/");
        return new Uri(uri, "embeddings").ToString();
    }
}
