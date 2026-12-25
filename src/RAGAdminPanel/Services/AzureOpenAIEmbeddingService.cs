using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using RAGAdminPanel.Configuration;

namespace RAGAdminPanel.Services;

/// <summary>
/// Azure OpenAI serwis embeddingów - wysoka jakość, kosztuje API
/// </summary>
public class AzureOpenAIEmbeddingService : IEmbeddingService
{
    public const string ServiceId = "azureopenai";
    private readonly IEmbeddingGenerator<string, Embedding<float>>? _embeddingService;
    private IEmbeddingGenerator<string, Embedding<float>> Generator =>
        _embeddingService ?? throw new ProviderConfigurationException(ServiceId, "Brak skonfigurowanego generatora wektorów.");
    private readonly ILogger<AzureOpenAIEmbeddingService> _logger;
    private readonly string _modelName;

    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;

    public AzureOpenAIEmbeddingService(
        IOptions<RAGConfiguration> options,
        ILogger<AzureOpenAIEmbeddingService> logger,
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService,
        [FromKeyedServices(ServiceId)] IEmbeddingGenerator<string, Embedding<float>>? embeddingService = null)
    {
        _embeddingService = embeddingService;
        _logger = logger;
        _configManager = configManager;
        _notificationService = notificationService;
        _modelName = options.Value.AzureOpenAI.EmbeddingModel;
    }

    public async Task<ReadOnlyMemory<float>?> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default)
    {
        try
        {
            // Waliduj konfigurację Azure OpenAI
            await _configManager.GetValidatedProviderConfigAsync("azureopenai", "generowanie embeddings", cancellationToken);
            
            _logger.LogDebug("Generowanie Azure OpenAI embeddingu dla tekstu o długości: {Length}", text.Length);
            
            var embeddings = await Generator.GenerateAsync([text], cancellationToken: cancellationToken);
            return embeddings.Single().Vector;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (ApiKeyException)
        {
            await _notificationService.NotifyMissingApiKeyAsync("azureopenai", "generowanie embeddings", cancellationToken);
            throw;
        }
        catch (ProviderConfigurationException)
        {
            await _notificationService.NotifyInvalidProviderConfigAsync("azureopenai", "nieprawidłowa konfiguracja", cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas generowania Azure OpenAI embeddingu");
            
            // Sprawdź czy to może być problem z konfiguracją
            var validation = await _notificationService.ValidateProviderAsync("azureopenai", cancellationToken);
            if (!validation.IsValid)
            {
                await _notificationService.NotifyInvalidProviderConfigAsync("azureopenai", string.Join(", ", validation.Issues), cancellationToken);
            }
            
            return null;
        }
    }

    public async Task<IList<ReadOnlyMemory<float>>> GenerateEmbeddingsAsync(IList<string> texts, CancellationToken cancellationToken = default)
    {
        try
        {
            // Waliduj konfigurację Azure OpenAI
            await _configManager.GetValidatedProviderConfigAsync("azureopenai", "generowanie embeddings", cancellationToken);
            
            _logger.LogDebug("Generowanie {Count} Azure OpenAI embeddingów", texts.Count);
            
            var outputs = await Generator.GenerateAsync(texts, cancellationToken: cancellationToken);
            if (outputs.Count != texts.Count)
                throw new InvalidDataException("Liczba wektorów nie zgadza się z liczbą tekstów.");
            return [.. outputs.Select(output => output.Vector)];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (ApiKeyException)
        {
            await _notificationService.NotifyMissingApiKeyAsync("azureopenai", "generowanie embeddings", cancellationToken);
            throw;
        }
        catch (ProviderConfigurationException)
        {
            await _notificationService.NotifyInvalidProviderConfigAsync("azureopenai", "nieprawidłowa konfiguracja", cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas generowania Azure OpenAI embeddingów");
            
            var validation = await _notificationService.ValidateProviderAsync("azureopenai", cancellationToken);
            if (!validation.IsValid)
            {
                await _notificationService.NotifyInvalidProviderConfigAsync("azureopenai", string.Join(", ", validation.Issues), cancellationToken);
            }
            
            throw;
        }
    }

    public EmbeddingProviderInfo GetProviderInfo()
    {
        return new EmbeddingProviderInfo(
            Name: "Azure OpenAI",
            ModelName: _modelName,
            Dimensions: _modelName.Contains("large", StringComparison.OrdinalIgnoreCase) ? 3072 : 1536,
            IsLocal: false,
            Description: "Wektory z usługi Azure OpenAI wybranej w konfiguracji aplikacji."
        );
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var config = await _configManager.GetProviderConfigAsync("azureopenai", cancellationToken);
            return config.HasApiKey && config.HasBaseUrl && _embeddingService != null;
        }
        catch
        {
            return false;
        }
    }
}