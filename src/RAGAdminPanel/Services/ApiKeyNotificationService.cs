using Microsoft.AspNetCore.SignalR;

namespace RAGAdminPanel.Services;

/// <summary>
/// Serwis zarządzający notyfikacjami o brakujących kluczach API
/// </summary>
public interface IApiKeyNotificationService
{
    Task NotifyMissingApiKeyAsync(string providerName, string operation, CancellationToken cancellationToken = default);
    Task NotifyInvalidProviderConfigAsync(string providerName, string issue, CancellationToken cancellationToken = default);
    Task<ApiKeyValidationResult> ValidateProviderAsync(string providerName, CancellationToken cancellationToken = default);
    Task<List<MissingApiKeyInfo>> GetMissingApiKeysAsync(CancellationToken cancellationToken = default);
}

public class ApiKeyNotificationService : IApiKeyNotificationService
{
    private readonly IConfigurationManager _configManager;
    private readonly IHubContext<SettingsHub> _settingsHub;
    private readonly ITenantProvider _tenantProvider;
    private readonly PanelEvents? _panel;
    private readonly ILogger<ApiKeyNotificationService> _logger;

    public ApiKeyNotificationService(
        IConfigurationManager configManager,
        IHubContext<SettingsHub> settingsHub,
        ITenantProvider tenantProvider,
        ILogger<ApiKeyNotificationService> logger, PanelEvents? panel = null)
    {
        _configManager = configManager;
        _settingsHub = settingsHub;
        _tenantProvider = tenantProvider;
        _panel = panel;
        _logger = logger;
    }

    public async Task NotifyMissingApiKeyAsync(string providerName, string operation, CancellationToken cancellationToken = default)
    {
        var notification = new ApiKeyNotification
        {
            Type = "MissingApiKey",
            ProviderName = providerName,
            Operation = operation,
            Message = GetMissingKeyMessage(providerName),
            SettingsUrl = GetSettingsUrl(providerName),
            ConfigExample = GetConfigExample(providerName),
            Timestamp = DateTime.UtcNow
        };

        _logger.LogWarning("Missing API key for {Provider} during {Operation}", providerName, operation);

        // Wyślij notyfikację przez SignalR
        try
        {
            var tenant = _tenantProvider.TenantId;
            if (_panel is not null) await _panel.PublishAsync(tenant, notification);
            await _settingsHub.Clients.Group($"ten:{tenant}")
                .SendCoreAsync("ApiKeyNotification", new object[] { notification }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send API key notification via SignalR");
        }
    }

    public async Task NotifyInvalidProviderConfigAsync(string providerName, string issue, CancellationToken cancellationToken = default)
    {
        var notification = new ApiKeyNotification
        {
            Type = "InvalidConfig",
            ProviderName = providerName,
            Message = $"Konfiguracja {providerName} jest nieprawidłowa: {issue}",
            SettingsUrl = GetSettingsUrl(providerName),
            ConfigExample = GetConfigExample(providerName),
            Timestamp = DateTime.UtcNow
        };

        try
        {
            var tenant = _tenantProvider.TenantId;
            if (_panel is not null) await _panel.PublishAsync(tenant, notification);
            await _settingsHub.Clients.Group($"ten:{tenant}")
                .SendCoreAsync("ApiKeyNotification", new object[] { notification }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send config validation notification via SignalR");
        }
    }

    public async Task<ApiKeyValidationResult> ValidateProviderAsync(string providerName, CancellationToken cancellationToken = default)
    {
        try
        {
            var config = await _configManager.GetProviderConfigAsync(providerName, cancellationToken);
            var result = new ApiKeyValidationResult
            {
                ProviderName = providerName,
                IsValid = config.IsValid,
                HasApiKey = config.HasApiKey,
                HasBaseUrl = config.HasBaseUrl,
                Issues = new List<string>()
            };

            if (!config.HasApiKey && RequiresApiKey(providerName))
            {
                result.Issues.Add("Brak klucza API");
            }

            if (!config.HasBaseUrl && RequiresBaseUrl(providerName))
            {
                result.Issues.Add("Brak URL endpointu");
            }

            if (string.IsNullOrEmpty(config.ChatModel) && string.IsNullOrEmpty(config.EmbeddingModel))
            {
                result.Issues.Add("Brak konfiguracji modelu");
            }

            // Jeśli wykryto problemy, oznacz jako niepoprawny
            if (result.Issues.Count > 0)
            {
                result.IsValid = false;
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to validate provider {Provider}", providerName);
            return new ApiKeyValidationResult
            {
                ProviderName = providerName,
                IsValid = false,
                Issues = new List<string> { $"Błąd walidacji: {ex.Message}" }
            };
        }
    }

    public async Task<List<MissingApiKeyInfo>> GetMissingApiKeysAsync(CancellationToken cancellationToken = default)
    {
        var missing = new List<MissingApiKeyInfo>();
        var allProviders = new[] { "openai", "azureopenai", "googlegemini", "anthropic", "xai", "cohere", "openrouter", "customopenai" };

        foreach (var provider in allProviders)
        {
            var validation = await ValidateProviderAsync(provider, cancellationToken);
            if (!validation.IsValid)
            {
                missing.Add(new MissingApiKeyInfo
                {
                    ProviderName = provider,
                    DisplayName = GetProviderDisplayName(provider),
                    Issues = validation.Issues,
                    SettingsUrl = GetSettingsUrl(provider),
                    Priority = GetProviderPriority(provider)
                });
            }
        }

        return missing.OrderBy(x => x.Priority).ToList();
    }

    private static string GetMissingKeyMessage(string providerName) => providerName.ToLower() switch
    {
        "openai" => "🔑 Brak klucza API OpenAI. Wpisz go w Ustawieniach, aby korzystać z GPT-4 i embeddings OpenAI.",
        "googlegemini" => "🔑 Brak klucza API Google Gemini. Wpisz go w Ustawieniach, aby korzystać z modeli Gemini.",
        "anthropic" => "🔑 Brak klucza API Anthropic. Wpisz go w Ustawieniach, aby korzystać z Claude.",
        "azureopenai" => "🔑 Brak konfiguracji Azure OpenAI. Ustaw endpoint i klucz w Ustawieniach.",
        "xai" => "🔑 Brak klucza API xAI. Wpisz go w Ustawieniach, aby korzystać z Grok.",
        "cohere" => "🔑 Brak klucza API Cohere. Wpisz go w Ustawieniach, aby korzystać z rerank i embeddings.",
        "openrouter" => "🔑 Brak klucza API OpenRouter. Wpisz go w Ustawieniach, aby uzyskać dostęp do wielu modeli.",
        "customopenai" => "🔑 Brak konfiguracji Custom OpenAI. Ustaw endpoint i klucz w Ustawieniach.",
        _ => $"🔑 Brak konfiguracji dla {providerName}. Ustaw odpowiednie parametry w Ustawieniach."
    };

    private static string GetSettingsUrl(string providerName) => providerName.ToLower() switch
    {
        "openai" => "/settings#openai",
        "googlegemini" => "/settings#gemini",
        "anthropic" => "/settings#anthropic",
        "azureopenai" => "/settings#azure",
        "xai" => "/settings#xai",
        "cohere" => "/settings#cohere",
        "openrouter" => "/settings#openrouter",
        "customopenai" => "/settings#custom",
        _ => "/settings"
    };

    private static string GetProviderDisplayName(string providerName) => providerName.ToLower() switch
    {
        "openai" => "OpenAI",
        "googlegemini" => "Google Gemini",
        "anthropic" => "Anthropic Claude",
        "azureopenai" => "Azure OpenAI",
        "xai" => "xAI Grok",
        "cohere" => "Cohere",
        "openrouter" => "OpenRouter",
        "customopenai" => "Custom OpenAI",
        _ => providerName
    };

    private static int GetProviderPriority(string providerName) => providerName.ToLower() switch
    {
        "openai" => 1,
        "anthropic" => 2,
        "googlegemini" => 3,
        "azureopenai" => 4,
        "cohere" => 5,
        "openrouter" => 6,
        "xai" => 7,
        "customopenai" => 8,
        _ => 999
    };

    private static bool RequiresApiKey(string providerName) => providerName.ToLower() switch
    {
        "local" => false,
        "ollama" => false,
        _ => true
    };

    private static bool RequiresBaseUrl(string providerName) => providerName.ToLower() switch
    {
        "azureopenai" => true,
        "customopenai" => true,
        "openrouter" => false, // ma domyślny
        "ollama" => false, // ma domyślny
        _ => false
    };

    private static string GetConfigExample(string providerName) => providerName.ToLower() switch
    {
        "openai" => "Jak uzyskać klucz:\n1. Idź na https://platform.openai.com\n2. Zaloguj się lub zarejestruj\n3. Przejdź do API Keys\n4. Utwórz nowy klucz\n5. Skopiuj i wklej w Ustawieniach",
        "googlegemini" => "Jak uzyskać klucz:\n1. Idź na https://ai.google.dev\n2. Zaloguj się kontem Google\n3. Utwórz nowy projekt\n4. Wygeneruj API key\n5. Skopiuj i wklej w Ustawieniach",
        "anthropic" => "Jak uzyskać klucz:\n1. Idź na https://console.anthropic.com\n2. Zaloguj się lub zarejestruj\n3. Przejdź do API Keys\n4. Utwórz nowy klucz\n5. Skopiuj i wklej w Ustawieniach",
        "azureopenai" => "Jak skonfigurować:\n1. Utwórz zasób Azure OpenAI w Azure Portal\n2. Wdróż model (np. gpt-4)\n3. Skopiuj Endpoint i API Key z zakładki Keys and Endpoint\n4. Wklej w Ustawieniach",
        _ => $"Skonfiguruj {providerName} w Ustawieniach, aby móc z niego korzystać."
    };
}

/// <summary>
/// Notyfikacja o brakującym kluczu API
/// </summary>
public class ApiKeyNotification
{
    public string Type { get; set; } = string.Empty; // MissingApiKey, InvalidConfig
    public string ProviderName { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string SettingsUrl { get; set; } = string.Empty;
    public string ConfigExample { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }
}

/// <summary>
/// Wynik walidacji konfiguracji providera
/// </summary>
public class ApiKeyValidationResult
{
    public string ProviderName { get; set; } = string.Empty;
    public bool IsValid { get; set; }
    public bool HasApiKey { get; set; }
    public bool HasBaseUrl { get; set; }
    public List<string> Issues { get; set; } = new();
}

/// <summary>
/// Informacje o brakującym kluczu API
/// </summary>
public class MissingApiKeyInfo
{
    public string ProviderName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public List<string> Issues { get; set; } = new();
    public string SettingsUrl { get; set; } = string.Empty;
    public int Priority { get; set; }
}