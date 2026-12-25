using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using RAGAdminPanel.Models;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;

namespace RAGAdminPanel.Services;

/// <summary>
/// Implementacja serwisu LLM z użyciem Semantic Kernel
/// </summary>
public class LLMService : ILLMService
{
    private readonly Kernel _kernel;
    private readonly ILogger<LLMService> _logger;
    private readonly IConfigurationManager _configManager;
    private readonly IApiKeyNotificationService _notificationService;

    // Prompty systemowe
    private const string SystemPrompt = @"
Jesteś inteligentnym asystentem AI specjalizującym się w analizie dokumentów i udzielaniu precyzyjnych odpowiedzi na podstawie kontekstu.

ZASADY:
1. Odpowiadaj TYLKO na podstawie podanego kontekstu z wyszukiwania
2. Jeśli informacji nie ma w kontekście, jasno to zaznacz
3. Zawsze podawaj źródła informacji
4. Bądź precyzyjny i konkretny
5. Używaj języka polskiego
6. Strukturyzuj odpowiedzi używając nagłówków i list
7. Jeśli kontekst jest niewystarczający, zasugeruj doprecyzowanie pytania

FORMAT ODPOWIEDZI:
## Odpowiedź

[Główna treść odpowiedzi]

## Źródła
- [Lista wykorzystanych źródeł]

## Dodatkowe informacje
[Jeśli potrzebne]
";

    private const string ConversationalPrompt = @"
Jesteś inteligentnym asystentem prowadzącym konwersację z użytkownikiem. 
Masz dostęp do historii rozmowy i aktualnego kontekstu z wyszukiwania.

UWZGLĘDNIJ:
- Historię poprzednich pytań i odpowiedzi
- Kontekst konwersacji
- Aktualne źródła z wyszukiwania

Kontynuuj konwersację w naturalny sposób, odnosząc się do wcześniejszych tematów gdy to zasadne.
";

    public LLMService(
        Kernel kernel, 
        ILogger<LLMService> logger,
        IConfigurationManager configManager,
        IApiKeyNotificationService notificationService)
    {
        _kernel = kernel;
        _logger = logger;
        _configManager = configManager;
        _notificationService = notificationService;
    }

    private Kernel GetKernelForOverrides(LLMGenerationOptions options)
    {
        Console.WriteLine($"LLMService: GetKernelForOverrides called");
        Console.WriteLine($"LLMService: ProviderOverride: {options.ProviderOverride ?? "NULL"}");
        Console.WriteLine($"LLMService: ModelOverride: {options.ModelOverride ?? "NULL"}");
        Console.WriteLine($"LLMService: ApiKeyOverride: {(string.IsNullOrWhiteSpace(options.ApiKeyOverride) ? "NULL/EMPTY" : "EXISTS")}");
        Console.WriteLine($"LLMService: BaseUrlOverride: {options.BaseUrlOverride ?? "NULL"}");
        
        // Użyj domyślnego kernela, jeżeli nie podano żadnych poświadczeń/endpointu.
        // Sama zmiana providera/modelu bez klucza nie powinna wymuszać konstrukcji nowego kernela (unikamy apiKey="custom").
        var hasApiKey = !string.IsNullOrWhiteSpace(options.ApiKeyOverride);
        var hasBaseUrl = !string.IsNullOrWhiteSpace(options.BaseUrlOverride);
        
        Console.WriteLine($"LLMService: hasApiKey: {hasApiKey}, hasBaseUrl: {hasBaseUrl}");
        
        if (!hasApiKey && !hasBaseUrl)
        {
            Console.WriteLine($"LLMService: ❌ Using default kernel (no API key or BaseURL override)");
            return _kernel;
        }
        
        Console.WriteLine($"LLMService: ✅ Building custom kernel with overrides");

        // Zbuduj tymczasowy Kernel z odpowiednim providerem
        var services = new ServiceCollection();
        var kb = services.AddKernel();

        // default httpClient
        HttpClient? http = null;
        if (hasBaseUrl)
        {
            http = new HttpClient { BaseAddress = new Uri(options.BaseUrlOverride!) };
            if (hasApiKey)
            {
                // Konfiguruj header w zależności od providera
                if (options.ProviderOverride == "GoogleGemini")
                {
                    http.DefaultRequestHeaders.Add("x-goog-api-key", options.ApiKeyOverride);
                }
                else
                {
                    http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", options.ApiKeyOverride);
                }
            }
        }

        // Dla Google Gemini używamy specjalnej konfiguracji
        if (options.ProviderOverride == "GoogleGemini")
        {
            // Google Gemini wymaga specjalnego BaseUrl jeśli nie podano
            if (!hasBaseUrl && hasApiKey)
            {
                http = new HttpClient { BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/") };
                http.DefaultRequestHeaders.Add("x-goog-api-key", options.ApiKeyOverride);
            }
            
            kb.AddOpenAIChatCompletion(
                modelId: options.ModelOverride ?? "gemini-2.5-pro",
                apiKey: options.ApiKeyOverride ?? string.Empty,
                httpClient: http);
        }
        else if (options.ProviderOverride == "AzureOpenAI")
        {
            // Azure OpenAI – użyj dedykowanej metody SK
            kb.AddAzureOpenAIChatCompletion(
                deploymentName: options.ModelOverride ?? "gpt-4o",
                endpoint: options.BaseUrlOverride ?? string.Empty,
                apiKey: options.ApiKeyOverride ?? string.Empty);
        }
        else
        {
            // Pozostałe providery (OpenAI-compatible)
            kb.AddOpenAIChatCompletion(
                modelId: options.ModelOverride ?? "gpt-4o",
                apiKey: options.ApiKeyOverride ?? string.Empty,
                httpClient: http);
        }

        var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<Kernel>();
    }

    public async Task<LLMResponse> GenerateResponseAsync(
        string userQuery, 
        List<SearchResultItem> searchResults, 
        LLMGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        options ??= new LLMGenerationOptions();

        _logger.LogInformation(
            "Generowanie odpowiedzi LLM dla zapytania: '{Query}' z {SourceCount} źródłami | Overrides: provider={Provider}, model={Model}, baseUrl={BaseUrl}, apiKeySet={ApiKeySet}",
            userQuery,
            searchResults.Count,
            options.ProviderOverride ?? "<none>",
            options.ModelOverride ?? "<none>",
            string.IsNullOrWhiteSpace(options.BaseUrlOverride) ? "<none>" : options.BaseUrlOverride,
            !string.IsNullOrWhiteSpace(options.ApiKeyOverride));

        try
        {
            // Przygotuj kontekst z wyników wyszukiwania
            var context = PrepareContext(searchResults, options.MaxSources);
            var sources = PrepareSourceReferences(searchResults, options.MaxSources);

            // Zbuduj prompt
            var prompt = BuildPrompt(userQuery, context, options);

            // Konfiguruj ustawienia wykonania – tylko jawnie ustawione przez użytkownika
            var executionSettings = new OpenAIPromptExecutionSettings();
            if (options.MaxTokens.HasValue) executionSettings.MaxTokens = options.MaxTokens.Value;
            if (options.Temperature.HasValue) executionSettings.Temperature = options.Temperature.Value;
            if (options.TopP.HasValue) executionSettings.TopP = options.TopP.Value;
            if (options.FrequencyPenalty.HasValue) executionSettings.FrequencyPenalty = options.FrequencyPenalty.Value;
            if (options.PresencePenalty.HasValue) executionSettings.PresencePenalty = options.PresencePenalty.Value;

            // Wybierz kernel (globalny lub tymczasowy z override)
            var kernel = GetKernelForOverrides(options);
            // Generuj odpowiedź
            string generatedText;
            try
            {
                var response = await kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
                generatedText = response.GetValue<string>() ?? string.Empty;
            }
            catch (Exception ex)
            {
                var message = ex.Message;
                if (message.Contains("invalid_api_key", StringComparison.OrdinalIgnoreCase) || message.Contains("Incorrect API key", StringComparison.OrdinalIgnoreCase))
                {
                    message += " — Ustaw poprawny API Key w Ustawieniach → Chat LLM (i/lub Analysis).";
                }
                _logger.LogError(ex,
                    "[LLM] Błąd InvokePromptAsync | Overrides: provider={Provider}, model={Model}, baseUrl={BaseUrl}, apiKeySet={ApiKeySet} | {Message}",
                    options.ProviderOverride ?? "<none>",
                    options.ModelOverride ?? "<none>",
                    string.IsNullOrWhiteSpace(options.BaseUrlOverride) ? "<none>" : options.BaseUrlOverride,
                    !string.IsNullOrWhiteSpace(options.ApiKeyOverride),
                    message);
                throw new InvalidOperationException(message, ex);
            }

            // Analizuj confidence
            var confidence = CalculateConfidence(generatedText, searchResults);

            // Generuj follow-up pytania
            var followUpQuestions = await GenerateFollowUpQuestionsAsync(userQuery, generatedText, searchResults, cancellationToken);

            stopwatch.Stop();

            var llmResponse = new LLMResponse
            {
                Response = generatedText,
                Confidence = confidence,
                Sources = sources,
                FollowUpQuestions = followUpQuestions.Take(3).ToList(),
                Metadata = new GenerationMetadata
                {
                    GenerationTime = stopwatch.Elapsed,
                    ModelUsed = GetModelInfo().ModelName,
                    UsedOptions = options,
                    TokensUsed = EstimateTokenCount(prompt + generatedText)
                }
            };

            // Dodaj alternatywne formaty jeśli potrzebne
            if (options.Style == ResponseStyle.Technical)
            {
                llmResponse.AlternativeFormats[OutputFormat.Markdown] = 
                    await ReformatContentAsync(generatedText, OutputFormat.Markdown, cancellationToken);
            }

            _logger.LogInformation("Odpowiedź LLM wygenerowana w {ElapsedMs}ms, confidence: {Confidence:F2}", 
                stopwatch.ElapsedMilliseconds, confidence);

            return llmResponse;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas generowania odpowiedzi LLM");
            throw;
        }
    }

    public async Task<LLMResponse> GenerateConversationalResponseAsync(
        string userQuery,
        List<SearchResultItem> searchResults,
        List<ConversationMessage> conversationHistory,
        LLMGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        options ??= new LLMGenerationOptions();

        // Przygotuj kontekst konwersacji i wyszukiwania
        var conversationContext = PrepareConversationContext(conversationHistory);
        var searchContext = PrepareContext(searchResults, options.MaxSources);

        // Ustawienia generowania
        var executionSettings = new OpenAIPromptExecutionSettings();
        if (options.MaxTokens.HasValue) executionSettings.MaxTokens = options.MaxTokens.Value;
        if (options.Temperature.HasValue) executionSettings.Temperature = options.Temperature.Value;
        if (options.TopP.HasValue) executionSettings.TopP = options.TopP.Value;
        if (options.FrequencyPenalty.HasValue) executionSettings.FrequencyPenalty = options.FrequencyPenalty.Value;
        if (options.PresencePenalty.HasValue) executionSettings.PresencePenalty = options.PresencePenalty.Value;

        // Wybierz kernel (globalny lub z override)
        var kernel = GetKernelForOverrides(options);
        var chat = kernel.Services.GetService<IChatCompletionService>();

        string generatedText = string.Empty;
        if (chat is not null)
        {
            // Tryb chat (z historią)
            var history = new ChatHistory();
            history.AddSystemMessage(ConversationalPrompt.Trim());
            if (!string.IsNullOrWhiteSpace(searchContext))
            {
                history.AddAssistantMessage($"KONTEKST Z WYSZUKIWANIA:\n{searchContext}");
            }
            if (!string.IsNullOrWhiteSpace(conversationContext))
            {
                history.AddAssistantMessage($"HISTORIA:\n{conversationContext}");
            }
            history.AddUserMessage(userQuery);

            try
            {
                var messages = await chat.GetChatMessageContentsAsync(history, executionSettings, kernel, cancellationToken);
                generatedText = string.Concat(messages.Select(m => m.Content));
            }
            catch (Exception ex)
            {
                var message = ex.Message;
                if (message.Contains("invalid_api_key", StringComparison.OrdinalIgnoreCase) || message.Contains("Incorrect API key", StringComparison.OrdinalIgnoreCase))
                {
                    message += " — Ustaw poprawny API Key w Ustawieniach → Chat LLM (i/lub Analysis).";
                }
                _logger.LogError(ex, "Błąd wywołania LLM: {Message}", message);
                throw new InvalidOperationException(message, ex);
            }
        }
        else
        {
            // Fallback: prompt jednorazowy
            var prompt = $@"{ConversationalPrompt}

HISTORIA KONWERSACJI:
{conversationContext}

AKTUALNY KONTEKST Z WYSZUKIWANIA:
{searchContext}

PYTANIE UŻYTKOWNIKA: {userQuery}

ODPOWIEDŹ:";

            var response = await kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
            generatedText = response.GetValue<string>() ?? string.Empty;
        }

        // Zbuduj odpowiedź LLM (spójnie z GenerateResponseAsync)
        var sources = PrepareSourceReferences(searchResults, options.MaxSources);
        var confidence = CalculateConfidence(generatedText, searchResults);
        var followUp = await GenerateFollowUpQuestionsAsync(userQuery, generatedText, searchResults, cancellationToken);

        stopwatch.Stop();

        return new LLMResponse
        {
            Response = generatedText,
            Confidence = confidence,
            Sources = sources,
            FollowUpQuestions = followUp.Take(3).ToList(),
            Metadata = new GenerationMetadata
            {
                GenerationTime = stopwatch.Elapsed,
                ModelUsed = options.ModelOverride ?? GetModelInfo().ModelName,
                UsedOptions = options,
                TokensUsed = EstimateTokenCount((conversationContext ?? string.Empty) + (searchContext ?? string.Empty) + userQuery + generatedText)
            }
        };
    }

    public async IAsyncEnumerable<string> GenerateConversationalResponseStreamAsync(
        string userQuery,
        List<SearchResultItem> searchResults,
        List<ConversationMessage> conversationHistory,
        LLMGenerationOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        options ??= new LLMGenerationOptions { UseStreaming = true };

        // Wygeneruj prompt konwersacyjny
        var conversationContext = PrepareConversationContext(conversationHistory);
        var searchContext = PrepareContext(searchResults, options.MaxSources);
        var prompt = $@"{ConversationalPrompt}

HISTORIA KONWERSACJI:
{conversationContext}

AKTUALNY KONTEKST Z WYSZUKIWANIA:
{searchContext}

PYTANIE UŻYTKOWNIKA: {userQuery}

ODPOWIEDŹ:";

        // 1) Spróbuj natywnego streamingu przez Semantic Kernel (OpenAI/Azure lub custom override)
        // Nie wszystkie modele pozwalają na nadpisywanie sampling params (np. gpt-5)
        // Jeżeli model nie wspiera tych parametrów, nie ustawiamy ich wcale – backend użyje domyślnych.
        var executionSettings = new OpenAIPromptExecutionSettings();
        // Zawsze ustawiamy tylko te parametry, które użytkownik jawnie podał
        if (options.MaxTokens.HasValue) executionSettings.MaxTokens = options.MaxTokens.Value;
        if (options.Temperature.HasValue) executionSettings.Temperature = options.Temperature.Value;
        if (options.TopP.HasValue) executionSettings.TopP = options.TopP.Value;
        if (options.FrequencyPenalty.HasValue) executionSettings.FrequencyPenalty = options.FrequencyPenalty.Value;
        if (options.PresencePenalty.HasValue) executionSettings.PresencePenalty = options.PresencePenalty.Value;

        var kernel = GetKernelForOverrides(options);
        var chat = kernel.Services.GetService<IChatCompletionService>();
        if (chat is not null)
        {
            var history = new ChatHistory();
            history.AddSystemMessage(ConversationalPrompt.Trim());
            if (!string.IsNullOrWhiteSpace(searchContext))
            {
                history.AddAssistantMessage($"KONTEKST Z WYSZUKIWANIA:\n{searchContext}");
            }
            if (!string.IsNullOrWhiteSpace(conversationContext))
            {
                history.AddAssistantMessage($"HISTORIA:\n{conversationContext}");
            }
            history.AddUserMessage(userQuery);

            await foreach (var update in GetStreamingWithFriendlyErrors(chat, history, executionSettings, kernel, cancellationToken))
            {
                var token = update;
                if (!string.IsNullOrEmpty(token))
                {
                    yield return token;
                }
            }
            yield break; // zakończ po natywnym streamingu
        }

        // 2) Fallback: pseudo-streaming (dzielenie pełnej odpowiedzi)
        string? fullText = null;
        try
        {
            try
            {
                var resp = await kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
                fullText = resp.GetValue<string>() ?? string.Empty;
            }
            catch (Exception ex)
            {
                var message = ex.Message;
                if (message.Contains("invalid_api_key", StringComparison.OrdinalIgnoreCase) || message.Contains("Incorrect API key", StringComparison.OrdinalIgnoreCase))
                {
                    message += " — Ustaw poprawny API Key w Ustawieniach → Chat LLM (i/lub Analysis).";
                }
                _logger.LogError(ex, "Błąd wywołania LLM (fallback): {Message}", message);
                throw new InvalidOperationException(message, ex);
            }
        }
        catch (OperationCanceledException)
        {
            yield break;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas pseudo-streamingu odpowiedzi");
            fullText = $"Błąd: {ex.Message}";
        }

        if (!string.IsNullOrEmpty(fullText))
        {
            foreach (var part in SplitForStreaming(fullText))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return part;
                await Task.Delay(20, cancellationToken);
            }
        }
    }

    private async IAsyncEnumerable<string> GetStreamingWithFriendlyErrors(
        IChatCompletionService chat,
        ChatHistory history,
        OpenAIPromptExecutionSettings executionSettings,
        Kernel kernel,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        IAsyncEnumerable<StreamingChatMessageContent> stream;
        try
        {
            stream = chat.GetStreamingChatMessageContentsAsync(history, executionSettings, kernel, cancellationToken);
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            if (message.Contains("invalid_api_key", StringComparison.OrdinalIgnoreCase) || message.Contains("Incorrect API key", StringComparison.OrdinalIgnoreCase))
            {
                message += " — Ustaw poprawny API Key w Ustawieniach → Chat LLM (i/lub Analysis).";
            }
            _logger.LogError(ex, "Błąd streamingu LLM (init): {Message}", message);
            throw new InvalidOperationException(message, ex);
        }

        await foreach (var update in stream)
        {
            yield return update?.Content ?? string.Empty;
        }
    }

    public async Task<string> SummarizeContentAsync(
        string content, 
        SummaryType summaryType = SummaryType.Bullet, 
        int maxLength = 500,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(content))
            return "";

        var prompt = summaryType switch
        {
            SummaryType.Bullet => $@"
Streść następujący tekst w formie punktów. Maksymalnie {maxLength} znaków.

TEKST:
{content}

STRESZCZENIE W PUNKTACH:",

            SummaryType.Executive => $@"
Stwórz executive summary następującego tekstu. Maksymalnie {maxLength} znaków.

TEKST:
{content}

EXECUTIVE SUMMARY:",

            SummaryType.Technical => $@"
Stwórz techniczne streszczenie następującego tekstu. Maksymalnie {maxLength} znaków.

TEKST:
{content}

STRESZCZENIE TECHNICZNE:",

            _ => $@"
Streść następujący tekst. Maksymalnie {maxLength} znaków.

TEKST:
{content}

STRESZCZENIE:"
        };

        try
        {
            var response = await _kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
            return response.GetValue<string>() ?? "";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas streszczania treści");
            return "Błąd podczas streszczania treści.";
        }
    }

    public async Task<QueryImprovementSuggestion> AnalyzeAndImproveQueryAsync(
        string userQuery, 
        CancellationToken cancellationToken = default)
    {
        var prompt = $@"
Przeanalizuj następujące zapytanie użytkownika i zasugeruj ulepszenia aby uzyskać lepsze wyniki wyszukiwania.

ZAPYTANIE: {userQuery}

Odpowiedz w formacie JSON:
{{
    ""originalQuery"": ""{userQuery}"",
    ""improvedQuery"": ""[ulepszone zapytanie]"",
    ""improvements"": [""lista usprawnień""],
    ""contextualQuestions"": [""dodatkowe pytania kontekstowe""],
    ""expectedImprovement"": 0.8
}}

ANALIZA:";

        try
        {
            var response = await _kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
            var jsonResponse = response.GetValue<string>() ?? "";

            // Próbuj parsować JSON
            try
            {
                var suggestion = JsonSerializer.Deserialize<QueryImprovementSuggestion>(jsonResponse);
                return suggestion ?? new QueryImprovementSuggestion { OriginalQuery = userQuery };
            }
            catch
            {
                // Fallback jeśli JSON się nie parsuje
                return new QueryImprovementSuggestion 
                { 
                    OriginalQuery = userQuery,
                    ImprovedQuery = userQuery,
                    Improvements = new List<string> { "Dodaj więcej konkretnych słów kluczowych" },
                    ExpectedImprovement = 0.5
                };
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas analizy zapytania");
            return new QueryImprovementSuggestion { OriginalQuery = userQuery };
        }
    }

    public async Task<QueryImprovementSuggestion> AnalyzeAndImproveQueryAsync(
        string userQuery,
        List<ConversationMessage> recentMessages,
        CancellationToken cancellationToken = default)
    {
        var last5 = recentMessages.TakeLast(5).ToList();
        var history = string.Join("\n", last5.Select(m => $"{(m.Role == MessageRole.User ? "Użytkownik" : "Asystent")}: {m.Content}"));

        var prompt = $@"
Weź pod uwagę historię ostatnich wiadomości i przeformułuj zapytanie użytkownika, eliminując anafory typu 'o tym', 'to', itp. Zwróć konkretną wersję zapytania do wyszukiwarki oraz ewentualne filtry i kluczowe encje.

HISTORIA (ostatnie 5):
{history}

AKTUALNE ZAPYTANIE: {userQuery}

Odpowiedz w JSON:
{{
  ""originalQuery"": ""{userQuery}"",
  ""improvedQuery"": ""..."",
  ""improvements"": [""...""],
  ""entities"": [""...""],
  ""suggestedFilters"": {{""fileTypes"": [""pdf""], ""dateAfter"": ""2023-01-01""}},
  ""needGraphExpansion"": false,
  ""graphHints"": {{""maxHops"": 2, ""limit"": 20}}
}}";

        try
        {
            var response = await _kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
            var jsonResponse = response.GetValue<string>() ?? "";
            try
            {
                var suggestion = JsonSerializer.Deserialize<QueryImprovementSuggestion>(jsonResponse);
                return suggestion ?? new QueryImprovementSuggestion { OriginalQuery = userQuery };
            }
            catch
            {
                return new QueryImprovementSuggestion { OriginalQuery = userQuery, ImprovedQuery = userQuery };
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas kontekstowej analizy zapytania");
            return new QueryImprovementSuggestion { OriginalQuery = userQuery };
        }
    }

    public async Task<List<string>> GenerateFollowUpQuestionsAsync(
        string userQuery,
        string generatedResponse,
        List<SearchResultItem> searchResults,
        CancellationToken cancellationToken = default)
    {
        var context = string.Join("\n", searchResults.Take(3).Select(r => r.DocumentTitle));

        var prompt = $@"
Na podstawie pytania użytkownika, wygenerowanej odpowiedzi i dostępnych dokumentów, zasugeruj 3 follow-up pytania.

ORYGINALNE PYTANIE: {userQuery}

ODPOWIEDŹ: {generatedResponse}

DOSTĘPNE DOKUMENTY: {context}

Wygeneruj 3 konkretne pytania które użytkownik może chcieć zadać jako kolejne. Każde pytanie w nowej linii, rozpoczynaj od ""- "".

PYTANIA FOLLOW-UP:";

        try
        {
            var response = await _kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
            var responseText = response.GetValue<string>() ?? "";

            // Ekstraktuj pytania z odpowiedzi
            var questions = responseText
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.Trim().StartsWith("-"))
                .Select(line => line.Trim().TrimStart('-').Trim())
                .Take(3)
                .ToList();

            return questions;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas generowania follow-up pytań");
            return new List<string>();
        }
    }

    public async Task<ResponseQualityAssessment> AssessResponseQualityAsync(
        string userQuery,
        string generatedResponse,
        List<SearchResultItem> searchResults,
        CancellationToken cancellationToken = default)
    {
        var prompt = $@"
Oceń jakość następującej odpowiedzi na zapytanie użytkownika. Użyj skali 0.0-1.0.

ZAPYTANIE: {userQuery}
ODPOWIEDŹ: {generatedResponse}
LICZBA ŹRÓDEŁ: {searchResults.Count}

Oceń:
1. Relevance (czy odpowiedź odnosi się do pytania)
2. Completeness (czy odpowiedź jest kompletna)
3. Accuracy (czy informacje są dokładne)
4. Clarity (czy odpowiedź jest jasna)

Odpowiedz w formacie JSON:
{{
    ""relevanceScore"": 0.8,
    ""completenessScore"": 0.7,
    ""accuracyScore"": 0.9,
    ""clarityScore"": 0.8,
    ""overallScore"": 0.8,
    ""issues"": [""lista problemów""],
    ""suggestions"": [""lista sugestii""],
    ""isReliable"": true
}}

OCENA:";

        try
        {
            var response = await _kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
            var jsonResponse = response.GetValue<string>() ?? "";

            try
            {
                var assessment = JsonSerializer.Deserialize<ResponseQualityAssessment>(jsonResponse);
                return assessment ?? new ResponseQualityAssessment 
                { 
                    OverallScore = 0.7,
                    RelevanceScore = 0.7,
                    CompletenessScore = 0.7,
                    AccuracyScore = 0.7,
                    ClarityScore = 0.7,
                    IsReliable = true
                };
            }
            catch
            {
                return new ResponseQualityAssessment 
                { 
                    OverallScore = 0.7,
                    RelevanceScore = 0.7,
                    CompletenessScore = 0.7,
                    AccuracyScore = 0.7,
                    ClarityScore = 0.7,
                    IsReliable = true
                };
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas oceny jakości odpowiedzi");
            return new ResponseQualityAssessment { OverallScore = 0.5, IsReliable = false };
        }
    }

    public async Task<DocumentInsights> ExtractDocumentInsightsAsync(
        Models.Document document,
        InsightExtractionType extractionType = InsightExtractionType.KeyPoints,
        CancellationToken cancellationToken = default)
    {
        var content = document.Content.Length > 4000 
            ? document.Content.Substring(0, 4000) + "..." 
            : document.Content;

        var prompt = extractionType switch
        {
            InsightExtractionType.KeyPoints => $@"
Wyekstraktuj kluczowe punkty z następującego dokumentu:

TYTUŁ: {document.Title}
TREŚĆ: {content}

Zwróć 5-10 najważniejszych punktów w formie listy.",

            InsightExtractionType.Summary => $@"
Stwórz streszczenie następującego dokumentu:

TYTUŁ: {document.Title}
TREŚĆ: {content}

STRESZCZENIE:",

            InsightExtractionType.Topics => $@"
Zidentyfikuj główne tematy w następującym dokumencie:

TYTUŁ: {document.Title}
TREŚĆ: {content}

GŁÓWNE TEMATY:",

            _ => $@"
Przeanalizuj następujący dokument i podaj:
1. Kluczowe punkty
2. Streszczenie
3. Główne tematy
4. Sugerowane tagi

TYTUŁ: {document.Title}
TREŚĆ: {content}

ANALIZA:"
        };

        try
        {
            var response = await _kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
            var result = response.GetValue<string>() ?? "";

            return new DocumentInsights
            {
                Summary = result,
                KeyPoints = ExtractListItems(result),
                MainTopics = ExtractTopics(result),
                SuggestedTags = GenerateTags(document.Title, result),
                Complexity = AnalyzeTextComplexity(content)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas ekstrakcji insights z dokumentu");
            return new DocumentInsights();
        }
    }

    public async Task<string> ReformatContentAsync(
        string content,
        OutputFormat outputFormat,
        CancellationToken cancellationToken = default)
    {
        var prompt = outputFormat switch
        {
            OutputFormat.Markdown => $@"
Przepisz następującą treść w formacie Markdown:

{content}

MARKDOWN:",

            OutputFormat.HTML => $@"
Przepisz następującą treść w formacie HTML:

{content}

HTML:",

            OutputFormat.Bullet => $@"
Przepisz następującą treść w formie punktów:

{content}

PUNKTY:",

            OutputFormat.Table => $@"
Jeśli to możliwe, przepisz następującą treść w formie tabeli:

{content}

TABELA:",

            _ => content
        };

        if (outputFormat == OutputFormat.PlainText || outputFormat == OutputFormat.JSON)
        {
            return content; // Nie trzeba przetwarzać
        }

        try
        {
            var response = await _kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
            return response.GetValue<string>() ?? content;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas reformatowania treści");
            return content;
        }
    }

    public LLMModelInfo GetModelInfo()
    {
        try
        {
            var config = _configManager.GetProviderConfigAsync("llm").GetAwaiter().GetResult();
            return new LLMModelInfo
            {
                ModelName = config.ChatModel ?? "gemini-2.5-flash-lite",
                Provider = config.ProviderName ?? "GoogleGemini",
                Version = "2.5",
                MaxTokens = 8192,
                SupportedLanguages = new List<string> { "pl", "en" },
                Capabilities = new Dictionary<string, object>
                {
                    { "chat", true },
                    { "completion", true },
                    { "summarization", true },
                    { "translation", true }
                }
            };
        }
        catch
        {
            return new LLMModelInfo
            {
                ModelName = "gemini-2.5-flash-lite",
                Provider = "GoogleGemini",
                Version = "2.5",
                MaxTokens = 8192,
                SupportedLanguages = new List<string> { "pl", "en" },
                Capabilities = new Dictionary<string, object>
                {
                    { "chat", true },
                    { "completion", true },
                    { "summarization", true },
                    { "translation", true }
                }
            };
        }
    }

    public async Task<LLMHealthStatus> CheckModelHealthAsync(CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var status = new LLMHealthStatus();

        try
        {
            // Sprawdź konfigurację LLM i zbuduj kernel na podstawie bieżących ustawień (z UI/app)
            var config = await _configManager.GetValidatedProviderConfigAsync("llm", "sprawdzanie dostępności", cancellationToken);

            // Użyj istniejącego kernela jeśli ma skonfigurowany chat service; w innym wypadku zbuduj tymczasowy na podstawie konfiguracji
            var kernelToUse = _kernel;
            if (_kernel.Services.GetService<IChatCompletionService>() is null)
            {
                var options = new LLMGenerationOptions
                {
                    ProviderOverride = config.ProviderName,
                    ModelOverride = config.ChatModel,
                    ApiKeyOverride = config.ApiKey,
                    BaseUrlOverride = config.BaseUrl
                };
                kernelToUse = GetKernelForOverrides(options);
            }

            // Test prostego zapytania
            var testResponse = await kernelToUse.InvokePromptAsync("Odpowiedz jednym słowem: działa", cancellationToken: cancellationToken);
            var result = testResponse.GetValue<string>() ?? "";

            stopwatch.Stop();

            status.IsAvailable = !string.IsNullOrEmpty(result);
            status.ResponseTime = stopwatch.Elapsed;
            status.LastChecked = DateTime.UtcNow;

            if (!status.IsAvailable)
            {
                status.Issues.Add("Model nie odpowiada na test zapytania");
            }

            status.Metrics["testResponse"] = result;
            status.Metrics["provider"] = config.ProviderName ?? "";
            status.Metrics["model"] = config.ChatModel ?? "";
        }
        catch (ApiKeyException)
        {
            stopwatch.Stop();
            status.IsAvailable = false;
            status.ResponseTime = stopwatch.Elapsed;
            status.Issues.Add("Brak poprawnego klucza API dla LLM");
            await _notificationService.NotifyMissingApiKeyAsync("llm", "sprawdzanie dostępności", cancellationToken);
        }
        catch (ProviderConfigurationException ex)
        {
            stopwatch.Stop();
            status.IsAvailable = false;
            status.ResponseTime = stopwatch.Elapsed;
            status.Issues.Add($"Nieprawidłowa konfiguracja LLM: {ex.Message}");
            await _notificationService.NotifyInvalidProviderConfigAsync("llm", ex.Message, cancellationToken);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            status.IsAvailable = false;
            status.ResponseTime = stopwatch.Elapsed;
            status.Issues.Add($"Błąd podczas testowania modelu: {ex.Message}");
            
            var validation = await _notificationService.ValidateProviderAsync("llm", cancellationToken);
            if (validation != null && !validation.IsValid)
            {
                await _notificationService.NotifyInvalidProviderConfigAsync("llm", string.Join(", ", validation.Issues), cancellationToken);
            }
        }

        return status;
    }

    public async Task<List<GraphRelationSuggestion>> ExtractGraphRelationshipsAsync(
        Models.Document document,
        CancellationToken cancellationToken = default)
    {
        // Weź do 20 najważniejszych chunków (najdłuższe/kluczowe) do ekstrakcji relacji
        var chunks = document.Chunks
            .OrderByDescending(c => c.Content?.Length ?? 0)
            .Take(20)
            .ToList();

        if (chunks.Count < 2)
            return new List<GraphRelationSuggestion>();

        var compact = string.Join("\n\n", chunks.Select(c => $"[CHUNK {c.Id}]\n{c.Content}"));

        var prompt = $@"Zadanie: Wyekstrahuj relacje pomiędzy podanymi fragmentami dokumentu.
Zwróć WYŁĄCZNIE czysty JSON w postaci tablicy obiektów:
[
  {{ ""fromChunkId"": ""<GUID>"", ""toChunkId"": ""<GUID>"", ""relationshipType"": ""RELATES_TO|CAUSES|DEPENDS_ON|MENTIONS"", ""description"": ""..."", ""confidence"": 0.8 }}
]

Fragmenty:
{compact}

Wynik JSON:";

        try
        {
            var response = await _kernel.InvokePromptAsync(prompt, cancellationToken: cancellationToken);
            var json = response.GetValue<string>() ?? "[]";

            // Spróbuj zparsować listę relacji
            var suggestions = JsonSerializer.Deserialize<List<GraphRelationSuggestion>>(json);
            if (suggestions == null)
            {
                return new List<GraphRelationSuggestion>();
            }

            // Filtrowanie duplikatów i sanity-check
            var filtered = suggestions
                .Where(s => !string.IsNullOrWhiteSpace(s.FromChunkId) && !string.IsNullOrWhiteSpace(s.ToChunkId))
                .Where(s => s.FromChunkId != s.ToChunkId)
                .GroupBy(s => ($"{s.FromChunkId}->{s.ToChunkId}:{s.RelationshipType}").ToLowerInvariant())
                .Select(g => g.OrderByDescending(x => x.Confidence).First())
                .ToList();

            return filtered;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd LLM podczas ekstrakcji relacji grafowych dla dokumentu {DocumentId}", document.Id);
            return new List<GraphRelationSuggestion>();
        }
    }

    #region Private Methods

    private string PrepareContext(List<SearchResultItem> searchResults, int maxSources)
    {
        var context = new StringBuilder();
        
        foreach (var result in searchResults.Take(maxSources))
        {
            context.AppendLine($"## Źródło: {result.DocumentTitle}");
            context.AppendLine($"Treść: {result.Content}");
            if (!string.IsNullOrEmpty(result.ExtendedContext))
            {
                context.AppendLine($"Kontekst: {result.ExtendedContext}");
            }
            context.AppendLine($"Podobieństwo: {result.SimilarityScore:F2}");
            context.AppendLine();
        }

        return context.ToString();
    }

    private List<SourceReference> PrepareSourceReferences(List<SearchResultItem> searchResults, int maxSources)
    {
        return searchResults.Take(maxSources).Select(result =>
        {
            var excerpt = Fragments.SourceExcerpt.At(result.Content, 0, 200);
            bool located = result.StartPosition >= 0 && result.EndPosition - result.StartPosition == result.Content.Length;
            return new SourceReference
            {
                SourceId = result.Id,
                DocumentId = result.DocumentId,
                DocumentTitle = result.DocumentTitle,
                ContentSnippet = result.Content[excerpt.Range],
                StartPosition = located ? result.StartPosition : null,
                EndPosition = located ? result.StartPosition + excerpt.End : null,
                SimilarityScore = result.SimilarityScore,
                SourceType = result.DocumentType
            };
        }).ToList();
    }

    private string BuildPrompt(string userQuery, string context, LLMGenerationOptions options)
    {
        var prompt = new StringBuilder();
        
        prompt.AppendLine(SystemPrompt);
        prompt.AppendLine();
        
        if (!string.IsNullOrEmpty(options.CustomPromptTemplate))
        {
            prompt.AppendLine(options.CustomPromptTemplate);
            prompt.AppendLine();
        }

        prompt.AppendLine("KONTEKST Z WYSZUKIWANIA:");
        prompt.AppendLine(context);
        prompt.AppendLine();
        
        prompt.AppendLine($"PYTANIE UŻYTKOWNIKA: {userQuery}");
        prompt.AppendLine();
        
        prompt.AppendLine("ODPOWIEDŹ:");

        return prompt.ToString();
    }

    private string PrepareConversationContext(List<ConversationMessage> messages)
    {
        var context = new StringBuilder();
        
        foreach (var message in messages.TakeLast(10)) // Ostatnie 10 wiadomości
        {
            var role = message.Role == MessageRole.User ? "Użytkownik" : "Asystent";
            context.AppendLine($"{role}: {message.Content}");
        }

        return context.ToString();
    }

    private double CalculateConfidence(string response, List<SearchResultItem> sources)
    {
        if (string.IsNullOrEmpty(response) || !sources.Any())
            return 0.0;

        // Prosta heurystyka confidence based na:
        // 1. Długość odpowiedzi
        // 2. Similarity score źródeł
        // 3. Liczba źródeł

        var averageSimilarity = sources.Average(s => s.SimilarityScore);
        var responseLength = Math.Min(response.Length / 1000.0, 1.0); // Normalizuj do 1.0
        var sourceCount = Math.Min(sources.Count / 5.0, 1.0); // Normalizuj do 1.0

        var confidence = (averageSimilarity * 0.5) + (responseLength * 0.3) + (sourceCount * 0.2);
        
        return Math.Min(confidence, 1.0);
    }

    private int EstimateTokenCount(string text)
    {
        // Prosta estymacja tokenów (około 4 znaki = 1 token dla języków europejskich)
        return text.Length / 4;
    }

    private static IEnumerable<string> SplitForStreaming(string text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        var separators = new[] { "\n\n", "\n", ". " };
        var parts = text.Split(separators, StringSplitOptions.None);
        foreach (var p in parts)
        {
            if (!string.IsNullOrWhiteSpace(p))
            {
                yield return p + "\n";
            }
        }
    }

    private List<string> ExtractListItems(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return lines
            .Where(line => line.Trim().StartsWith("-") || line.Trim().StartsWith("•") || 
                          Regex.IsMatch(line.Trim(), @"^\d+\."))
            .Select(line => Regex.Replace(line.Trim(), @"^[-•\d\.]\s*", ""))
            .Where(item => !string.IsNullOrEmpty(item))
            .ToList();
    }

    private List<string> ExtractTopics(string text)
    {
        // Prosta ekstrakcja tematów z tekstu
        var words = text.ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 4)
            .GroupBy(w => w)
            .OrderByDescending(g => g.Count())
            .Take(5)
            .Select(g => g.Key)
            .ToList();

        return words;
    }

    private List<string> GenerateTags(string title, string content)
    {
        var allText = $"{title} {content}".ToLowerInvariant();
        var words = allText
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 3)
            .GroupBy(w => w)
            .OrderByDescending(g => g.Count())
            .Take(10)
            .Select(g => g.Key)
            .ToList();

        return words;
    }

    private TextComplexity AnalyzeTextComplexity(string text)
    {
        if (string.IsNullOrEmpty(text))
            return new TextComplexity();

        var sentences = text.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        
        var avgWordsPerSentence = sentences.Length > 0 ? words.Length / sentences.Length : 0;
        var avgSyllablesPerWord = EstimateAverageSyllables(words);
        
        var level = avgWordsPerSentence switch
        {
            < 10 => ComplexityLevel.Simple,
            < 20 => ComplexityLevel.Medium,
            < 30 => ComplexityLevel.Complex,
            _ => ComplexityLevel.VeryComplex
        };

        return new TextComplexity
        {
            Level = level,
            AverageWordsPerSentence = avgWordsPerSentence,
            AverageSyllablesPerWord = avgSyllablesPerWord,
            ReadabilityScore = Math.Max(0, 100 - (avgWordsPerSentence * 2) - (avgSyllablesPerWord * 10))
        };
    }

    private int EstimateAverageSyllables(string[] words)
    {
        if (!words.Any()) return 0;
        
        var totalSyllables = words.Sum(word => Math.Max(1, word.Count(c => "aeiouąęłóyAEIOUĄĘŁÓY".Contains(c))));
        return totalSyllables / words.Length;
    }

    #endregion
}
