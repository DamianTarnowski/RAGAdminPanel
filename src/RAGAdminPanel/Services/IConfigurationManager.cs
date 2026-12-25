using RAGAdminPanel.Configuration;

namespace RAGAdminPanel.Services;

/// <summary>
/// Centralny interfejs zarządzania konfiguracją dla wszystkich providerów AI i modeli
/// </summary>
public interface IConfigurationManager
{
    void Invalidate();

    // Pobieranie konfiguracji providerów
    Task<ProviderConfiguration> GetProviderConfigAsync(string providerName, CancellationToken cancellationToken = default);
    Task<ProviderConfiguration> GetEmbeddingProviderConfigAsync(CancellationToken cancellationToken = default);
    Task<ProviderConfiguration> GetChatProviderConfigAsync(CancellationToken cancellationToken = default);
    Task<ProviderConfiguration> GetRerankProviderConfigAsync(CancellationToken cancellationToken = default);
    
    // Pobieranie nazw modeli
    Task<string> GetEmbeddingModelAsync(string? providerOverride = null, CancellationToken cancellationToken = default);
    Task<string> GetChatModelAsync(string? providerOverride = null, CancellationToken cancellationToken = default);
    Task<string> GetRerankModelAsync(string? providerOverride = null, CancellationToken cancellationToken = default);
    
    // Pobieranie aktualnie aktywnych providerów
    Task<string> GetActiveEmbeddingProviderAsync(CancellationToken cancellationToken = default);
    Task<string> GetActiveChatProviderAsync(CancellationToken cancellationToken = default);
    Task<string> GetActiveRerankProviderAsync(CancellationToken cancellationToken = default);
    
    // Pobieranie konfiguracji z możliwością override z UI Settings
    Task<T> GetConfigSectionAsync<T>(string sectionName, CancellationToken cancellationToken = default) where T : class, new();
    
    // Weryfikacja dostępności providerów
    Task<bool> IsProviderAvailableAsync(string providerName, CancellationToken cancellationToken = default);
    Task<List<string>> GetAvailableProvidersAsync(string providerType, CancellationToken cancellationToken = default);
    
    // Dodatkowe metody walidacji
    Task<ProviderConfiguration> GetValidatedProviderConfigAsync(string providerName, string operation = "", CancellationToken cancellationToken = default);
    Task<Dictionary<string, ApiKeyValidationResult>> ValidateAllProvidersAsync(CancellationToken cancellationToken = default);
    Task<List<string>> GetReadyProvidersAsync(string providerType, CancellationToken cancellationToken = default);
}

/// <summary>
/// Ujednolicona konfiguracja providera z wszystkimi niezbędnymi parametrami
/// </summary>
public class ProviderConfiguration
{
    public string ProviderName { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public string ChatModel { get; set; } = string.Empty;
    public string EmbeddingModel { get; set; } = string.Empty;
    public string RerankModel { get; set; } = string.Empty;
    public int EmbeddingDimensions { get; set; }
    public Dictionary<string, object> AdditionalProperties { get; set; } = new();
    
    public bool HasApiKey => !string.IsNullOrWhiteSpace(ApiKey);
    public bool HasBaseUrl => !string.IsNullOrWhiteSpace(BaseUrl);
    public bool IsValid => HasApiKey || HasBaseUrl;
}