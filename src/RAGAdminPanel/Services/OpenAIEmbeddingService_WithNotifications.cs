using System.Text.Json;
using System.Text;

namespace RAGAdminPanel.Services;

/// <summary>
/// Przykład zaktualizowanego OpenAIEmbeddingService z systemem notyfikacji o brakujących kluczach
/// </summary>
public class OpenAIEmbeddingService_WithNotifications : IEmbeddingService
{
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;
    private readonly HttpClient _httpClient;
    private readonly ILogger<OpenAIEmbeddingService> _logger;

    public OpenAIEmbeddingService_WithNotifications(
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
            // Użyj walidowanej konfiguracji - rzuci ApiKeyException z user-friendly wiadomością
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
            int i = 0;
            foreach (var element in embeddings.EnumerateArray())
            {
                embeddingArray[i++] = element.GetSingle();
            }

            _logger.LogInformation("[OpenAIEmb] Success: {Dimensions} dimensions", embeddingArray.Length);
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

    private static int GetModelDimensions(string model) => model switch
    {
        "text-embedding-ada-002" => 1536,
        "text-embedding-3-small" => 1536,
        "text-embedding-3-large" => 3072,
        _ => 1536
    };

    private static string BuildEmbeddingsUrl(string baseUrl)
    {
        var uri = new Uri(baseUrl.TrimEnd('/') + "/");
        return new Uri(uri, "embeddings").ToString();
    }

    private static string? TryExtractOpenAIErrorMessage(string errorBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(errorBody);
            return doc.RootElement.GetProperty("error").GetProperty("message").GetString();
        }
        catch
        {
            return null;
        }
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

    public EmbeddingProviderInfo GetProviderInfo()
    {
        return new EmbeddingProviderInfo(
            "OpenAI",
            "text-embedding-3-small",
            1536,
            false,
            "OpenAI text embeddings with notifications"
        );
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
}

/// <summary>
/// Przykład LLM Service z notyfikacjami
/// </summary>
public class LLMService_WithNotifications_Example
{
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;
    private readonly ILogger<LLMService> _logger;

    public LLMService_WithNotifications_Example(
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService,
        ILogger<LLMService> logger)
    {
        _configManager = configManager;
        _notificationService = notificationService;
        _logger = logger;
    }

    public async Task<string> GenerateResponseAsync(string prompt, string? providerOverride = null, CancellationToken cancellationToken = default)
    {
        try
        {
            // Określ provider
            var provider = providerOverride ?? await _configManager.GetActiveChatProviderAsync(cancellationToken);
            
            // Waliduj konfigurację z informativnymi błędami
            var config = await _configManager.GetValidatedProviderConfigAsync(provider, "generowanie odpowiedzi", cancellationToken);

            // Loguj informacje o użytym providerze
            _logger.LogInformation("[LLM] Using {Provider} with model {Model}", config.ProviderName, config.ChatModel);

            // Tu byłaby implementacja generowania odpowiedzi...
            return $"Response from {config.ProviderName} using {config.ChatModel}";
        }
        catch (ApiKeyException ex)
        {
            // Powiadom o brakującym kluczu z kontekstem operacji
            await _notificationService.NotifyMissingApiKeyAsync(ex.ProviderName, ex.Operation, cancellationToken);
            
            // Rzuć z user-friendly wiadomością
            throw new InvalidOperationException($"Nie można wygenerować odpowiedzi: {ex.Message}");
        }
        catch (ProviderConfigurationException ex)
        {
            await _notificationService.NotifyInvalidProviderConfigAsync(ex.ProviderName, ex.ConfigurationIssue, cancellationToken);
            throw new InvalidOperationException($"Błąd konfiguracji providera: {ex.Message}");
        }
    }
}

/// <summary>
/// Przykład jak używać w RAGService - walidacja dostępnych providerów
/// </summary>
public class RAGService_ProviderValidation_Example
{
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;

    public RAGService_ProviderValidation_Example(
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService)
    {
        _configManager = configManager;
        _notificationService = notificationService;
    }

    /// <summary>
    /// Sprawdza dostępnych providerów przed rozpoczęciem operacji RAG
    /// </summary>
    public async Task<List<string>> GetAvailableProvidersForChatAsync(CancellationToken cancellationToken = default)
    {
        var ready = await _configManager.GetReadyProvidersAsync("chat", cancellationToken);
        
        if (ready.Count == 0)
        {
            // Brak gotowych providerów - wyślij notyfikację o potrzebie konfiguracji
            var missing = await _notificationService.GetMissingApiKeysAsync(cancellationToken);
            var topMissing = missing.FirstOrDefault();
            
            if (topMissing != null)
            {
                await _notificationService.NotifyMissingApiKeyAsync(
                    topMissing.ProviderName, 
                    "chat completion", 
                    cancellationToken);
            }
        }

        return ready;
    }

    /// <summary>
    /// Waliduje konfigurację przed uruchomieniem RAG pipeline
    /// </summary>
    public async Task ValidateRAGConfigurationAsync(CancellationToken cancellationToken = default)
    {
        var validation = await _configManager.ValidateAllProvidersAsync(cancellationToken);
        var issues = new List<string>();

        // Sprawdź embedding provider
        var embeddingProvider = await _configManager.GetActiveEmbeddingProviderAsync(cancellationToken);
        if (!validation.TryGetValue(embeddingProvider, out var embeddingValidation) || !embeddingValidation.IsValid)
        {
            issues.Add($"Embedding provider '{embeddingProvider}' nie jest dostępny");
            await _notificationService.NotifyMissingApiKeyAsync(embeddingProvider, "embeddings", cancellationToken);
        }

        // Sprawdź chat provider  
        var chatProvider = await _configManager.GetActiveChatProviderAsync(cancellationToken);
        if (!validation.TryGetValue(chatProvider, out var chatValidation) || !chatValidation.IsValid)
        {
            issues.Add($"Chat provider '{chatProvider}' nie jest dostępny");
            await _notificationService.NotifyMissingApiKeyAsync(chatProvider, "chat completion", cancellationToken);
        }

        if (issues.Count > 0)
        {
            throw new InvalidOperationException(
                $"RAG pipeline nie może zostać uruchomiony:\n• {string.Join("\n• ", issues)}\n\n" +
                "Skonfiguruj providery w Ustawieniach (/settings)");
        }
    }
}