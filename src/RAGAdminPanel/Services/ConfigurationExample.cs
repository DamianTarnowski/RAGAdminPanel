namespace RAGAdminPanel.Services;

/// <summary>
/// Przykład użycia ConfigurationManager z zapisywaniem/odczytywaniem kluczy API z bazy danych
/// </summary>
public class ConfigurationUsageExample
{
    private readonly IConfigurationManager _configManager;
    private readonly ISettingsService _settingsService;

    public ConfigurationUsageExample(IConfigurationManager configManager, ISettingsService settingsService)
    {
        _configManager = configManager;
        _settingsService = settingsService;
    }

    /// <summary>
    /// Przykład: zapisywanie kluczy API do bazy danych
    /// Te klucze będą automatycznie używane przez ConfigurationManager
    /// </summary>
    public async Task SaveApiKeysExampleAsync()
    {
        // Zapisanie kluczy API - będą przechowywane w bazie danych w tabeli ui_settings
        await _settingsService.SetSettingAsync("OpenAIApiKey", "sk-your-openai-key-here");
        await _settingsService.SetSettingAsync("GoogleGeminiApiKey", "your-gemini-key-here");
        await _settingsService.SetSettingAsync("AnthropicApiKey", "your-anthropic-key-here");
        
        // Zapisanie preferencji modeli
        await _settingsService.SetSettingAsync("OpenAIChatModel", "gpt-4o");
        await _settingsService.SetSettingAsync("OpenAIEmbeddingModel", "text-embedding-3-small");
        
        // Zapisanie URL-i (np. dla custom endpoints)
        await _settingsService.SetSettingAsync("OpenAIBaseUrl", "https://api.openai.com/v1");
        await _settingsService.SetSettingAsync("CustomOpenAIBaseUrl", "https://api.deepseek.com/v1");
        
        // Zapisanie active provider (nadpisze konfigurację z appsettings.json)
        await _settingsService.SetSettingAsync("EmbeddingProvider", "OpenAI");
        await _settingsService.SetSettingAsync("ChatProvider", "OpenAI");
    }

    /// <summary>
    /// Przykład: pobieranie konfiguracji - ConfigurationManager automatycznie łączy 
    /// ustawienia z appsettings.json z zapisanymi w bazie kluczami
    /// </summary>
    public async Task UseConfigurationExampleAsync()
    {
        // Pobierz konfigurację dla OpenAI - automatycznie połączy:
        // - BaseUrl z appsettings.json LUB z ustawień UI
        // - ApiKey z ustawień UI (jeśli zapisany) LUB z appsettings.json
        // - Model z ustawień UI (jeśli zapisany) LUB z appsettings.json
        var openAiConfig = await _configManager.GetProviderConfigAsync("openai");
        
        Console.WriteLine($"OpenAI API Key: {(openAiConfig.HasApiKey ? "***PRESENT***" : "MISSING")}");
        Console.WriteLine($"OpenAI Base URL: {openAiConfig.BaseUrl}");
        Console.WriteLine($"OpenAI Chat Model: {openAiConfig.ChatModel}");
        Console.WriteLine($"OpenAI Embedding Model: {openAiConfig.EmbeddingModel}");

        // Pobierz konfigurację aktywnego providera embeddings
        var embeddingConfig = await _configManager.GetEmbeddingProviderConfigAsync();
        Console.WriteLine($"Active Embedding Provider: {embeddingConfig.ProviderName}");

        // Pobierz aktualny model dla chatu (z uwzględnieniem override'ów z UI)
        var chatModel = await _configManager.GetChatModelAsync();
        Console.WriteLine($"Current Chat Model: {chatModel}");

        // Sprawdź dostępność providerów
        var availableProviders = await _configManager.GetAvailableProvidersAsync("chat");
        Console.WriteLine($"Available Chat Providers: {string.Join(", ", availableProviders)}");
    }

    /// <summary>
    /// Przykład: sprawdzanie i zarządzanie zapisanymi ustawieniami
    /// </summary>
    public async Task ManageSettingsExampleAsync()
    {
        // Pobierz wszystkie zapisane ustawienia
        var allSettings = await _settingsService.GetAllSettingsAsync();
        
        Console.WriteLine("Saved Settings:");
        foreach (var setting in allSettings)
        {
            var value = setting.Key.Contains("ApiKey") ? "***HIDDEN***" : setting.Value.ToString();
            Console.WriteLine($"  {setting.Key}: {value}");
        }

        // Sprawdź czy konkretny klucz jest zapisany
        var openAiKey = await _settingsService.GetSettingAsync("OpenAIApiKey");
        var hasOpenAiKey = !string.IsNullOrEmpty(openAiKey);
        Console.WriteLine($"OpenAI API Key saved: {hasOpenAiKey}");

        // Usuń klucz (ustaw na null)
        if (hasOpenAiKey)
        {
            await _settingsService.SetSettingAsync("OpenAIApiKey", null);
            Console.WriteLine("OpenAI API Key removed from database");
        }
    }

    /// <summary>
    /// Przykład: używanie w serwisie - tak jak w OpenAIEmbeddingService_Updated
    /// </summary>
    public async Task ServiceUsageExampleAsync()
    {
        // W rzeczywistym serwisie (np. w metodzie GenerateEmbeddingAsync):
        
        // 1. Pobierz konfigurację przez ConfigurationManager
        var config = await _configManager.GetProviderConfigAsync("openai");
        
        // 2. Sprawdź czy mamy klucz API
        if (!config.HasApiKey)
        {
            throw new InvalidOperationException(
                "OpenAI API key not found. Please set it in Settings page or in appsettings.json");
        }

        // 3. Użyj konfiguracji (API key, model, base URL są automatycznie pobrane)
        Console.WriteLine($"Using model: {config.EmbeddingModel}");
        Console.WriteLine($"Using endpoint: {config.BaseUrl}");
        Console.WriteLine($"API Key present: {config.HasApiKey}");
        
        // HttpClient będzie automatycznie skonfigurowany z właściwym API key i base URL
    }
}

/// <summary>
/// Przykład rozszerzenia dla łatwego dostępu do często używanych ustawień
/// </summary>
public static class ConfigurationManagerExtensions
{
    public static async Task<bool> HasOpenAIKeyAsync(this IConfigurationManager configManager)
    {
        var config = await configManager.GetProviderConfigAsync("openai");
        return config.HasApiKey;
    }

    public static async Task<bool> HasAnthropicKeyAsync(this IConfigurationManager configManager)
    {
        var config = await configManager.GetProviderConfigAsync("anthropic");
        return config.HasApiKey;
    }

    public static async Task<string> GetDefaultChatModelAsync(this IConfigurationManager configManager)
    {
        // Zwróć model aktywnego providera lub fallback
        try
        {
            return await configManager.GetChatModelAsync();
        }
        catch
        {
            return "gpt-4o"; // fallback
        }
    }
}