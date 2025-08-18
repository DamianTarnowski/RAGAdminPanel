using System.Text.Json;
using System.Text;

namespace RAGAdminPanel.Services;

/// <summary>
/// Zaktualizowana wersja OpenAIEmbeddingService używająca ConfigurationManager
/// Zastępuje bezpośrednie użycie RAGConfiguration centralizowanym zarządzaniem konfiguracją
/// </summary>
public class OpenAIEmbeddingService_Updated : IEmbeddingService
{
    private readonly IConfigurationManager _configManager;
    private readonly HttpClient _httpClient;
    private readonly ILogger<OpenAIEmbeddingService> _logger;
    private string? _lastModelUsed;

    public OpenAIEmbeddingService_Updated(
        IConfigurationManager configManager,
        HttpClient httpClient,
        ILogger<OpenAIEmbeddingService> logger)
    {
        _configManager = configManager;
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ReadOnlyMemory<float>?> GenerateEmbeddingAsync(
        string text, 
        CancellationToken cancellationToken = default)
    {
        try
        {
            // Pobierz konfigurację przez ConfigurationManager
            var config = await _configManager.GetProviderConfigAsync("openai", cancellationToken);
            
            if (!config.HasApiKey)
            {
                throw new InvalidOperationException("OpenAI: Brak API key. Ustaw klucz w konfiguracji lub w Ustawieniach.");
            }

            // Ustaw autoryzację na żądanie
            _httpClient.DefaultRequestHeaders.Authorization = 
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", config.ApiKey);

            // Ustal model i wymiary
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
            
            _logger.LogInformation("[OpenAIEmb] Start request: url={Url}, model={Model}, dims={Dims}, textLen={Len}", 
                url, model, requestedDimensions, text.Length);

            var response = await _httpClient.PostAsync(url, content, cancellationToken);
            
            if (!response.IsSuccessStatusCode)
            {
                var err = await response.Content.ReadAsStringAsync(cancellationToken);
                string details = TryExtractOpenAIErrorMessage(err) ?? err;
                _logger.LogWarning("[OpenAIEmb] HTTP error: status={Status} reason={Reason}, url={Url}, body={Body}", 
                    (int)response.StatusCode, response.ReasonPhrase, url, Truncate(details, 1000));
                throw new InvalidOperationException($"OpenAI embeddings HTTP {(int)response.StatusCode} {response.ReasonPhrase}: {details}");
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

            _logger.LogInformation("[OpenAIEmb] Generated embedding: {Dimensions} dimensions", embeddingArray.Length);
            return new ReadOnlyMemory<float>(embeddingArray);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[OpenAIEmb] Error generating embedding");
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
            "text-embedding-3-small", // Będzie pobrane z konfiguracji w rzeczywistej implementacji
            1536,
            false,
            "OpenAI text embeddings via ConfigurationManager"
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

    private static string Truncate(string text, int maxLength)
    {
        return text.Length <= maxLength ? text : text[..maxLength] + "...";
    }
}