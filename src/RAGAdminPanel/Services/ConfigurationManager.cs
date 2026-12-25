using Microsoft.Extensions.Options;
using RAGAdminPanel.Configuration;
using System.Collections.Concurrent;

namespace RAGAdminPanel.Services;

/// <summary>
/// Centralny serwis zarządzania konfiguracją dla wszystkich providerów AI i modeli
/// Łączy konfigurację z appsettings.json z preferencjami użytkownika z UI Settings
/// </summary>
public class ConfigurationManager : IConfigurationManager
{
    private readonly RAGConfiguration _ragConfig;
    private readonly ISettingsService _settingsService;
    private readonly ILogger<ConfigurationManager> _logger;
    
    private readonly ITenantProvider _tenant;
    private readonly ConcurrentDictionary<(Guid Tenant, string Name), (ProviderConfiguration Value, long ReadAt)> _providerCache = new();
    private static readonly TimeSpan CacheExpiry = TimeSpan.FromMinutes(5);

    public ConfigurationManager(
        IOptions<RAGConfiguration> ragConfig,
        ISettingsService settingsService,
        ILogger<ConfigurationManager> logger, ITenantProvider? tenant = null)
    {
        _ragConfig = ragConfig.Value;
        _settingsService = settingsService;
        _logger = logger;
        _tenant = tenant ?? new TenantProvider();
    }

    private static string NormalizeProviderName(string providerName)
    {
        return providerName.ToLower() switch
        {
            // Mapowanie nazw używanych w UI na nazwy konfiguracji
            "openai" => "openai",
            "azure" or "azureopenai" => "azureopenai", 
            "google" or "googlegemini" or "gemini" => "googlegemini",
            "claude" or "anthropic" => "anthropic",
            "xai" => "xai",
            "cohere" => "cohere",
            "openrouter" => "openrouter",
            "custom" or "customopenai" => "customopenai",
            "ollama" => "ollama",
            "local" => "local",
            "embedding" => "local", // fallback for generic embedding provider
            _ => providerName.ToLower()
        };
    }

    public async Task<ProviderConfiguration> GetProviderConfigAsync(string providerName, CancellationToken cancellationToken = default)
    {
        var tenantId = _tenant.TenantId;
        var normalizedProviderName = NormalizeProviderName(providerName);
        // Specjalny alias: "llm" oznacza aktywnego providera czatu
        if (normalizedProviderName == "llm")
        {
            var activeChat = await GetActiveChatProviderAsync(cancellationToken);
            normalizedProviderName = NormalizeProviderName(activeChat);
        }
        var cacheKey = (tenantId, normalizedProviderName);
        if (_providerCache.TryGetValue(cacheKey, out var cached) &&
            TimeProvider.System.GetElapsedTime(cached.ReadAt) < CacheExpiry)
            return cached.Value;

        var config = await BuildProviderConfigAsync(normalizedProviderName, cancellationToken);
        if (_tenant.TenantId == tenantId)
            _providerCache[cacheKey] = (config, TimeProvider.System.GetTimestamp());
        return config;
    }

    public async Task<ProviderConfiguration> GetEmbeddingProviderConfigAsync(CancellationToken cancellationToken = default)
    {
        var activeProvider = await GetActiveEmbeddingProviderAsync(cancellationToken);
        return await GetProviderConfigAsync(activeProvider, cancellationToken);
    }

    public async Task<ProviderConfiguration> GetChatProviderConfigAsync(CancellationToken cancellationToken = default)
    {
        var activeProvider = await GetActiveChatProviderAsync(cancellationToken);
        return await GetProviderConfigAsync(activeProvider, cancellationToken);
    }

    public async Task<ProviderConfiguration> GetRerankProviderConfigAsync(CancellationToken cancellationToken = default)
    {
        var activeProvider = await GetActiveRerankProviderAsync(cancellationToken);
        return await GetProviderConfigAsync(activeProvider, cancellationToken);
    }

    public async Task<string> GetEmbeddingModelAsync(string? providerOverride = null, CancellationToken cancellationToken = default)
    {
        var provider = providerOverride ?? await GetActiveEmbeddingProviderAsync(cancellationToken);
        var config = await GetProviderConfigAsync(provider, cancellationToken);
        return config.EmbeddingModel;
    }

    public async Task<string> GetChatModelAsync(string? providerOverride = null, CancellationToken cancellationToken = default)
    {
        var provider = providerOverride ?? await GetActiveChatProviderAsync(cancellationToken);
        var config = await GetProviderConfigAsync(provider, cancellationToken);
        return config.ChatModel;
    }

    public async Task<string> GetRerankModelAsync(string? providerOverride = null, CancellationToken cancellationToken = default)
    {
        var provider = providerOverride ?? await GetActiveRerankProviderAsync(cancellationToken);
        var config = await GetProviderConfigAsync(provider, cancellationToken);
        return config.RerankModel;
    }

    public async Task<string> GetActiveEmbeddingProviderAsync(CancellationToken cancellationToken = default)
    {
        // Preferencje UI mają pierwszeństwo nad konfiguracją systemową
        var uiProvider = await GetUiSettingAsync("EmbeddingProvider", cancellationToken);
        return !string.IsNullOrWhiteSpace(uiProvider) ? uiProvider : _ragConfig.EmbeddingProvider;
    }

    public async Task<string> GetActiveChatProviderAsync(CancellationToken cancellationToken = default)
    {
        // Logika określania providera dla LLM - może być różna od embedding providera
        var uiProvider = await GetUiSettingAsync("ChatProvider", cancellationToken);
        if (!string.IsNullOrWhiteSpace(uiProvider))
            return uiProvider;
            
        // Fallback do embedding providera lub domyślnego
        return await GetActiveEmbeddingProviderAsync(cancellationToken);
    }

    public async Task<string> GetActiveRerankProviderAsync(CancellationToken cancellationToken = default)
    {
        var uiProvider = await GetUiSettingAsync("RerankingProvider", cancellationToken);
        return !string.IsNullOrWhiteSpace(uiProvider) ? uiProvider : _ragConfig.RerankingProvider;
    }

    public async Task<T> GetConfigSectionAsync<T>(string sectionName, CancellationToken cancellationToken = default) 
        where T : class, new()
    {
        // Implementacja ogólnego pobierania sekcji konfiguracji
        var property = typeof(RAGConfiguration).GetProperty(sectionName);
        if (property?.GetValue(_ragConfig) is T section)
        {
            return section;
        }
        
        _logger.LogWarning("Configuration section {SectionName} not found", sectionName);
        return new T();
    }

    public async Task<bool> IsProviderAvailableAsync(string providerName, CancellationToken cancellationToken = default)
    {
        try
        {
            var config = await GetProviderConfigAsync(providerName, cancellationToken);
            return config.IsValid;
        }
        catch
        {
            return false;
        }
    }

    public async Task<List<string>> GetAvailableProvidersAsync(string providerType, CancellationToken cancellationToken = default)
    {
        var availableProviders = new List<string>();
        var allProviders = GetSupportedProviders(providerType);
        
        foreach (var provider in allProviders)
        {
            if (await IsProviderAvailableAsync(provider, cancellationToken))
            {
                availableProviders.Add(provider);
            }
        }
        
        return availableProviders;
    }

    private async Task<ProviderConfiguration> BuildProviderConfigAsync(string providerName, CancellationToken cancellationToken)
    {
        var provider = providerName.ToLower();
        
        return provider switch
        {
            "openai" => await BuildOpenAIConfigAsync(cancellationToken),
            "azureopenai" => await BuildAzureOpenAIConfigAsync(cancellationToken),
            "googlegemini" => await BuildGoogleGeminiConfigAsync(cancellationToken),
            "anthropic" => await BuildAnthropicConfigAsync(cancellationToken),
            "xai" => await BuildXAIConfigAsync(cancellationToken),
            "cohere" => await BuildCohereConfigAsync(cancellationToken),
            "openrouter" => await BuildOpenRouterConfigAsync(cancellationToken),
            "customopenai" => await BuildCustomOpenAIConfigAsync(cancellationToken),
            "ollama" => await BuildOllamaConfigAsync(cancellationToken),
            "local" => BuildLocalConfig(),
            _ => throw new NotSupportedException($"Provider '{providerName}' is not supported")
        };
    }

    private async Task<ProviderConfiguration> BuildOpenAIConfigAsync(CancellationToken cancellationToken)
    {
        var baseConfig = _ragConfig.OpenAI;
        
        return new ProviderConfiguration
        {
            ProviderName = "OpenAI",
            ApiKey = await GetUiSettingAsync("OpenAIApiKey", cancellationToken) ?? baseConfig.ApiKey,
            BaseUrl = await GetUiSettingAsync("OpenAIBaseUrl", cancellationToken) ?? baseConfig.BaseUrl,
            ChatModel = await GetUiSettingAsync("OpenAIChatModel", cancellationToken) ?? baseConfig.ChatModel,
            EmbeddingModel = await GetUiSettingAsync("OpenAIEmbeddingModel", cancellationToken) ?? baseConfig.EmbeddingModel,
            EmbeddingDimensions = baseConfig.EmbeddingDimensions
        };
    }

    private async Task<ProviderConfiguration> BuildAzureOpenAIConfigAsync(CancellationToken cancellationToken)
    {
        var baseConfig = _ragConfig.AzureOpenAI;
        
        return new ProviderConfiguration
        {
            ProviderName = "AzureOpenAI",
            ApiKey = await GetUiSettingAsync("AzureOpenAIApiKey", cancellationToken) ?? baseConfig.ApiKey,
            BaseUrl = await GetUiSettingAsync("AzureOpenAIEndpoint", cancellationToken) ?? baseConfig.Endpoint,
            ChatModel = await GetUiSettingAsync("AzureOpenAIChatModel", cancellationToken) ?? baseConfig.ChatModel,
            EmbeddingModel = await GetUiSettingAsync("AzureOpenAIEmbeddingModel", cancellationToken) ?? baseConfig.EmbeddingModel
        };
    }

    private async Task<ProviderConfiguration> BuildGoogleGeminiConfigAsync(CancellationToken cancellationToken)
    {
        var baseConfig = _ragConfig.GoogleGemini;
        
        return new ProviderConfiguration
        {
            ProviderName = "GoogleGemini",
            ApiKey = await GetUiSettingAsync("GoogleGeminiApiKey", cancellationToken) ?? baseConfig.ApiKey,
            BaseUrl = await GetUiSettingAsync("GoogleGeminiBaseUrl", cancellationToken) ?? baseConfig.BaseUrl,
            ChatModel = await GetUiSettingAsync("GoogleGeminiChatModel", cancellationToken) ?? baseConfig.ChatModel,
            EmbeddingModel = await GetUiSettingAsync("GoogleGeminiEmbeddingModel", cancellationToken) ?? baseConfig.EmbeddingModel
        };
    }

    private async Task<ProviderConfiguration> BuildAnthropicConfigAsync(CancellationToken cancellationToken)
    {
        var baseConfig = _ragConfig.Anthropic;
        
        return new ProviderConfiguration
        {
            ProviderName = "Anthropic",
            ApiKey = await GetUiSettingAsync("AnthropicApiKey", cancellationToken) ?? baseConfig.ApiKey,
            BaseUrl = await GetUiSettingAsync("AnthropicBaseUrl", cancellationToken) ?? baseConfig.BaseUrl,
            ChatModel = await GetUiSettingAsync("AnthropicChatModel", cancellationToken) ?? baseConfig.ChatModel
        };
    }

    private async Task<ProviderConfiguration> BuildXAIConfigAsync(CancellationToken cancellationToken)
    {
        var baseConfig = _ragConfig.xAI;
        
        return new ProviderConfiguration
        {
            ProviderName = "xAI",
            ApiKey = await GetUiSettingAsync("xAIApiKey", cancellationToken) ?? baseConfig.ApiKey,
            BaseUrl = await GetUiSettingAsync("xAIBaseUrl", cancellationToken) ?? baseConfig.BaseUrl,
            ChatModel = await GetUiSettingAsync("xAIChatModel", cancellationToken) ?? baseConfig.ChatModel
        };
    }

    private async Task<ProviderConfiguration> BuildCohereConfigAsync(CancellationToken cancellationToken)
    {
        var baseConfig = _ragConfig.Cohere;
        
        return new ProviderConfiguration
        {
            ProviderName = "Cohere",
            ApiKey = await GetUiSettingAsync("CohereApiKey", cancellationToken) ?? baseConfig.ApiKey,
            BaseUrl = await GetUiSettingAsync("CohereBaseUrl", cancellationToken) ?? baseConfig.BaseUrl,
            ChatModel = await GetUiSettingAsync("CohereChatModel", cancellationToken) ?? baseConfig.ChatModel,
            EmbeddingModel = await GetUiSettingAsync("CohereEmbeddingModel", cancellationToken) ?? baseConfig.EmbeddingModel,
            RerankModel = await GetUiSettingAsync("CohereRerankModel", cancellationToken) ?? baseConfig.RerankModel
        };
    }

    private async Task<ProviderConfiguration> BuildOpenRouterConfigAsync(CancellationToken cancellationToken)
    {
        var baseConfig = _ragConfig.OpenRouter;
        
        return new ProviderConfiguration
        {
            ProviderName = "OpenRouter",
            ApiKey = await GetUiSettingAsync("OpenRouterApiKey", cancellationToken) ?? baseConfig.ApiKey,
            BaseUrl = await GetUiSettingAsync("OpenRouterBaseUrl", cancellationToken) ?? baseConfig.BaseUrl,
            ChatModel = await GetUiSettingAsync("OpenRouterChatModel", cancellationToken) ?? baseConfig.ChatModel
        };
    }

    private async Task<ProviderConfiguration> BuildCustomOpenAIConfigAsync(CancellationToken cancellationToken)
    {
        var baseConfig = _ragConfig.CustomOpenAI;
        
        return new ProviderConfiguration
        {
            ProviderName = "CustomOpenAI",
            ApiKey = await GetUiSettingAsync("CustomOpenAIApiKey", cancellationToken) ?? baseConfig.ApiKey,
            BaseUrl = await GetUiSettingAsync("CustomOpenAIBaseUrl", cancellationToken) ?? baseConfig.BaseUrl,
            ChatModel = await GetUiSettingAsync("CustomOpenAIChatModel", cancellationToken) ?? baseConfig.ChatModel,
            EmbeddingModel = await GetUiSettingAsync("CustomOpenAIEmbeddingModel", cancellationToken) ?? baseConfig.EmbeddingModel
        };
    }

    private async Task<ProviderConfiguration> BuildOllamaConfigAsync(CancellationToken cancellationToken)
    {
        var baseConfig = _ragConfig.Ollama;
        
        return new ProviderConfiguration
        {
            ProviderName = "Ollama",
            BaseUrl = await GetUiSettingAsync("OllamaBaseUrl", cancellationToken) ?? baseConfig.BaseUrl,
            ChatModel = await GetUiSettingAsync("OllamaChatModel", cancellationToken) ?? baseConfig.ChatModel,
            EmbeddingModel = await GetUiSettingAsync("OllamaEmbeddingModel", cancellationToken) ?? baseConfig.EmbeddingModel
        };
    }

    private ProviderConfiguration BuildLocalConfig()
    {
        return new ProviderConfiguration
        {
            ProviderName = "Local",
            BaseUrl = "local://",
            ChatModel = "local",
            EmbeddingModel = "local"
        };
    }

    private async Task<string?> GetUiSettingAsync(string settingName, CancellationToken cancellationToken)
    {
        try
        {
            return await _settingsService.GetSettingAsync(settingName, "default", cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to get UI setting: {SettingName}", settingName);
            return null;
        }
    }

    private static List<string> GetSupportedProviders(string providerType)
    {
        return providerType.ToLower() switch
        {
            "embedding" => new List<string> { "openai", "azureopenai", "googlegemini", "cohere", "ollama", "local" },
            "chat" => new List<string> { "openai", "azureopenai", "googlegemini", "anthropic", "xai", "openrouter", "customopenai", "ollama" },
            "rerank" => new List<string> { "cohere", "openai", "anthropic", "xai" },
            _ => new List<string>()
        };
    }

    /// <summary>
    /// Walidacja konfiguracji providera z informativnymi wyjątkami
    /// </summary>
    public async Task<ProviderConfiguration> GetValidatedProviderConfigAsync(string providerName, string operation = "", CancellationToken cancellationToken = default)
    {
        var config = await GetProviderConfigAsync(providerName, cancellationToken);

        // Zawsze sprawdzaj wymagane pola niezależnie od IsValid,
        // aby wyłapać np. brak klucza przy ustawionym BaseUrl.
        var issues = new List<string>();

        if (!config.HasApiKey && RequiresApiKey(providerName))
        {
            issues.Add("brak klucza API");
        }

        if (!config.HasBaseUrl && RequiresBaseUrl(providerName))
        {
            issues.Add("brak URL endpointu");
        }

        if (string.IsNullOrEmpty(config.ChatModel) && string.IsNullOrEmpty(config.EmbeddingModel))
        {
            issues.Add("brak konfiguracji modelu");
        }

        if (issues.Count > 0)
        {
            throw new ProviderConfigurationException(providerName, string.Join(", ", issues));
        }

        // Jeśli wciąż nieważne (brak jakichkolwiek danych), rzuć ogólny wyjątek
        if (!config.IsValid)
        {
            throw new ApiKeyException(providerName, operation);
        }

        return config;
    }

    /// <summary>
    /// Sprawdza czy provider wymaga klucza API
    /// </summary>
    public static bool RequiresApiKey(string providerName) => providerName.ToLower() switch
    {
        "local" => false,
        "ollama" => false,
        _ => true
    };

    /// <summary>
    /// Sprawdza czy provider wymaga URL endpointu
    /// </summary>
    public static bool RequiresBaseUrl(string providerName) => providerName.ToLower() switch
    {
        "azureopenai" => true,
        "customopenai" => true,
        _ => false
    };

    /// <summary>
    /// Sprawdza dostępność wszystkich providerów i zwraca raporty
    /// </summary>
    public async Task<Dictionary<string, ApiKeyValidationResult>> ValidateAllProvidersAsync(CancellationToken cancellationToken = default)
    {
        var results = new Dictionary<string, ApiKeyValidationResult>();
        var allProviders = new[] { "openai", "azureopenai", "googlegemini", "anthropic", "xai", "cohere", "openrouter", "customopenai", "ollama", "local" };

        foreach (var provider in allProviders)
        {
            try
            {
                var config = await GetProviderConfigAsync(provider, cancellationToken);
                var issues = new List<string>();

                if (!config.HasApiKey && RequiresApiKey(provider))
                    issues.Add("Brak klucza API");
                    
                if (!config.HasBaseUrl && RequiresBaseUrl(provider))
                    issues.Add("Brak URL endpointu");
                    
                if (string.IsNullOrEmpty(config.ChatModel) && string.IsNullOrEmpty(config.EmbeddingModel))
                    issues.Add("Brak konfiguracji modelu");

                results[provider] = new ApiKeyValidationResult
                {
                    ProviderName = provider,
                    IsValid = config.IsValid && issues.Count == 0,
                    HasApiKey = config.HasApiKey,
                    HasBaseUrl = config.HasBaseUrl,
                    Issues = issues
                };
            }
            catch (Exception ex)
            {
                results[provider] = new ApiKeyValidationResult
                {
                    ProviderName = provider,
                    IsValid = false,
                    Issues = new List<string> { $"Błąd walidacji: {ex.Message}" }
                };
            }
        }

        return results;
    }

    /// <summary>
    /// Pobiera listę providerów gotowych do użycia
    /// </summary>
    public async Task<List<string>> GetReadyProvidersAsync(string providerType, CancellationToken cancellationToken = default)
    {
        var readyProviders = new List<string>();
        var supportedProviders = GetSupportedProviders(providerType);
        
        foreach (var provider in supportedProviders)
        {
            try
            {
                await GetValidatedProviderConfigAsync(provider, cancellationToken: cancellationToken);
                readyProviders.Add(provider);
            }
            catch
            {
                // Provider nie jest gotowy - pomijamy
            }
        }
        
        return readyProviders;
    }

    public void Invalidate() => _providerCache.Clear();
}