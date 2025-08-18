#pragma warning disable SKEXP0001 // Experimental API usage

using Microsoft.Extensions.AI;
using Microsoft.SemanticKernel.Embeddings;

namespace RAGAdminPanel.Services;

/// <summary>
/// Azure OpenAI serwis embeddingów - wysoka jakość, kosztuje API
/// </summary>
public class AzureOpenAIEmbeddingService : IEmbeddingService
{
    private readonly ITextEmbeddingGenerationService _embeddingService;
    private readonly ILogger<AzureOpenAIEmbeddingService> _logger;
    private readonly string _modelName;

    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;

    public AzureOpenAIEmbeddingService(
        ITextEmbeddingGenerationService embeddingService,
        ILogger<AzureOpenAIEmbeddingService> logger,
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService)
    {
        _embeddingService = embeddingService;
        _logger = logger;
        _configManager = configManager;
        _notificationService = notificationService;
        _modelName = "text-embedding-ada-002"; // default
    }

    public async Task<ReadOnlyMemory<float>?> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default)
    {
        try
        {
            // Waliduj konfigurację Azure OpenAI
            var config = await _configManager.GetValidatedProviderConfigAsync("azureopenai", "generowanie embeddings", cancellationToken);
            
            _logger.LogDebug("Generowanie Azure OpenAI embeddingu dla tekstu o długości: {Length}", text.Length);
            
            var embeddings = await _embeddingService.GenerateEmbeddingsAsync([text], cancellationToken: cancellationToken);
            return embeddings.First();
        }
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
            var config = await _configManager.GetValidatedProviderConfigAsync("azureopenai", "generowanie embeddings", cancellationToken);
            
            _logger.LogDebug("Generowanie {Count} Azure OpenAI embeddingów", texts.Count);
            
            return await _embeddingService.GenerateEmbeddingsAsync(texts, cancellationToken: cancellationToken);
        }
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
            Dimensions: _modelName.Contains("ada-002") ? 1536 : 3072,
            IsLocal: false,
            Description: "Azure OpenAI embeddings - najwyższa jakość, wymaga API key"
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