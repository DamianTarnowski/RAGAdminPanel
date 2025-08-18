namespace RAGAdminPanel.Services;

/// <summary>
/// Wyjątek rzucany gdy brakuje klucza API z user-friendly wiadomością i linkiem do ustawień
/// </summary>
public class ApiKeyException : Exception
{
    public string ProviderName { get; }
    public string SettingsUrl { get; }
    public string ConfigurationHelp { get; }
    public string Operation { get; }

    public ApiKeyException(string providerName, string operation = "")
        : base(CreateMessage(providerName, operation))
    {
        ProviderName = providerName;
        Operation = operation;
        SettingsUrl = GetSettingsUrl(providerName);
        ConfigurationHelp = GetConfigurationHelp(providerName);
    }

    private static string CreateMessage(string providerName, string operation)
    {
        var operationText = string.IsNullOrEmpty(operation) ? "" : $" dla operacji '{operation}'";
        var displayName = GetProviderDisplayName(providerName);
        
        return $"🔑 Brak konfiguracji {displayName}{operationText}.\n\n" +
               $"💡 Ustaw klucz API w Ustawieniach (/settings#{GetSectionAnchor(providerName)}) lub w pliku konfiguracyjnym.\n\n" +
               $"📚 Pomoc: {GetQuickHelp(providerName)}";
    }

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

    private static string GetSettingsUrl(string providerName) => $"/settings#{GetSectionAnchor(providerName)}";

    private static string GetSectionAnchor(string providerName) => providerName.ToLower() switch
    {
        "openai" => "openai",
        "googlegemini" => "gemini", 
        "anthropic" => "anthropic",
        "azureopenai" => "azure",
        "xai" => "xai",
        "cohere" => "cohere",
        "openrouter" => "openrouter",
        "customopenai" => "custom",
        _ => "general"
    };

    private static string GetQuickHelp(string providerName) => providerName.ToLower() switch
    {
        "openai" => "Uzyskaj klucz na https://platform.openai.com → API Keys",
        "googlegemini" => "Uzyskaj klucz na https://ai.google.dev → Get API key",
        "anthropic" => "Uzyskaj klucz na https://console.anthropic.com → API Keys",
        "azureopenai" => "Utwórz zasób Azure OpenAI w Azure Portal",
        "xai" => "Uzyskaj klucz na https://console.x.ai → API Keys",
        "cohere" => "Uzyskaj klucz na https://dashboard.cohere.ai → API Keys",
        "openrouter" => "Uzyskaj klucz na https://openrouter.ai → Keys",
        "customopenai" => "Skonfiguruj własny endpoint OpenAI-compatible",
        _ => "Sprawdź dokumentację providera"
    };

    private static string GetConfigurationHelp(string providerName) => providerName.ToLower() switch
    {
        "openai" => """
            Konfiguracja OpenAI:
            1. Idź na https://platform.openai.com/api-keys
            2. Zaloguj się do konta OpenAI
            3. Kliknij "Create new secret key"
            4. Skopiuj klucz (zaczyna się od 'sk-')
            5. Wklej w Ustawieniach → OpenAI → API Key
            
            Lub dodaj do appsettings.json:
            "RAG": {
              "OpenAI": {
                "ApiKey": "sk-your-key-here"
              }
            }
            """,

        "googlegemini" => """
            Konfiguracja Google Gemini:
            1. Idź na https://ai.google.dev/
            2. Zaloguj się kontem Google
            3. Kliknij "Get API key in Google AI Studio"
            4. Utwórz nowy projekt lub wybierz istniejący
            5. Skopiuj wygenerowany klucz
            6. Wklej w Ustawieniach → Google Gemini → API Key
            
            Lub dodaj do appsettings.json:
            "RAG": {
              "GoogleGemini": {
                "ApiKey": "your-gemini-key-here"
              }
            }
            """,

        "anthropic" => """
            Konfiguracja Anthropic Claude:
            1. Idź na https://console.anthropic.com/
            2. Zaloguj się lub zarejestruj konto
            3. Przejdź do sekcji "API Keys"
            4. Kliknij "Create Key"
            5. Skopiuj klucz
            6. Wklej w Ustawieniach → Anthropic → API Key
            
            Lub dodaj do appsettings.json:
            "RAG": {
              "Anthropic": {
                "ApiKey": "your-anthropic-key-here"
              }
            }
            """,

        "azureopenai" => """
            Konfiguracja Azure OpenAI:
            1. Zaloguj się do Azure Portal
            2. Utwórz nowy zasób "Azure OpenAI Service"
            3. Wdróż model (np. gpt-4, text-embedding-ada-002)
            4. Przejdź do "Keys and Endpoint" w zasobie
            5. Skopiuj Endpoint i jeden z kluczy
            6. Wklej w Ustawieniach → Azure OpenAI
            
            Lub dodaj do appsettings.json:
            "RAG": {
              "AzureOpenAI": {
                "Endpoint": "https://your-resource.openai.azure.com/",
                "ApiKey": "your-azure-key-here"
              }
            }
            """,

        _ => $"Zobacz dokumentację dla {providerName} lub skontaktuj się z administratorem."
    };
}

/// <summary>
/// Rozszerzenie dla łatwego tworzenia ApiKeyException
/// </summary>
public static class ApiKeyExceptionExtensions
{
    public static ApiKeyException CreateApiKeyException(this string providerName, string operation = "")
    {
        return new ApiKeyException(providerName, operation);
    }
}

/// <summary>
/// Wyjątek dla problemów z konfiguracją providera (nie tylko brak klucza)
/// </summary>
public class ProviderConfigurationException : Exception
{
    public string ProviderName { get; }
    public string ConfigurationIssue { get; }
    public string SettingsUrl { get; }

    public ProviderConfigurationException(string providerName, string configurationIssue)
        : base($"Błąd konfiguracji {providerName}: {configurationIssue}\n\nSkonfiguruj w Ustawieniach: /settings#{GetSectionAnchor(providerName)}")
    {
        ProviderName = providerName;
        ConfigurationIssue = configurationIssue;
        SettingsUrl = $"/settings#{GetSectionAnchor(providerName)}";
    }

    private static string GetSectionAnchor(string providerName) => providerName.ToLower() switch
    {
        "openai" => "openai",
        "googlegemini" => "gemini",
        "anthropic" => "anthropic", 
        "azureopenai" => "azure",
        "xai" => "xai",
        "cohere" => "cohere",
        "openrouter" => "openrouter",
        "customopenai" => "custom",
        _ => "general"
    };
}