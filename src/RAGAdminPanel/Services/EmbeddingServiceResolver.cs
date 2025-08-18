namespace RAGAdminPanel.Services;

public interface IEmbeddingServiceResolver
{
    IEmbeddingService Get(string? providerOverride = null);
    Task<IEmbeddingService> GetAsync(string? providerOverride = null, CancellationToken cancellationToken = default);
}

public class EmbeddingServiceResolver : IEmbeddingServiceResolver
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfigurationManager _configManager;
    private readonly IEmbeddingService _defaultService;

    public EmbeddingServiceResolver(
        IServiceProvider serviceProvider,
        IConfigurationManager configManager,
        IEmbeddingService defaultService)
    {
        _serviceProvider = serviceProvider;
        _configManager = configManager;
        _defaultService = defaultService;
    }

    public IEmbeddingService Get(string? providerOverride = null)
    {
        // Synchroniczna wersja dla kompatybilności wstecznej
        var provider = providerOverride?.Trim();
        if (string.IsNullOrEmpty(provider))
        {
            try
            {
                var config = _configManager.GetProviderConfigAsync("embedding").GetAwaiter().GetResult();
                provider = config.ProviderName;
            }
            catch
            {
                provider = "local"; // fallback
            }
        }

        return provider.ToLower() switch
        {
            "local" => _serviceProvider.GetRequiredService<LocalEmbeddingService>(),
            "openai" => _serviceProvider.GetRequiredService<OpenAIEmbeddingService>(),
            "azureopenai" => _serviceProvider.GetRequiredService<AzureOpenAIEmbeddingService>(),
            "googlegemini" => _serviceProvider.GetRequiredService<GoogleGeminiEmbeddingService>(),
            "ollama" => _serviceProvider.GetRequiredService<OllamaEmbeddingService>(),
            _ => _defaultService
        };
    }

    public async Task<IEmbeddingService> GetAsync(string? providerOverride = null, CancellationToken cancellationToken = default)
    {
        var provider = providerOverride?.Trim();
        if (string.IsNullOrEmpty(provider))
        {
            try
            {
                var config = await _configManager.GetProviderConfigAsync("embedding", cancellationToken);
                provider = config.ProviderName;
            }
            catch
            {
                provider = "local"; // fallback
            }
        }

        return provider.ToLower() switch
        {
            "local" => _serviceProvider.GetRequiredService<LocalEmbeddingService>(),
            "openai" => _serviceProvider.GetRequiredService<OpenAIEmbeddingService>(),
            "azureopenai" => _serviceProvider.GetRequiredService<AzureOpenAIEmbeddingService>(),
            "googlegemini" => _serviceProvider.GetRequiredService<GoogleGeminiEmbeddingService>(),
            "ollama" => _serviceProvider.GetRequiredService<OllamaEmbeddingService>(),
            _ => _defaultService
        };
    }
}



