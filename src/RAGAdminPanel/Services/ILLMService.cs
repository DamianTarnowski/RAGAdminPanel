using RAGAdminPanel.Models;
using System.Text.Json.Serialization;
using Microsoft.SemanticKernel;

namespace RAGAdminPanel.Services;

/// <summary>
/// Serwis do generowania odpowiedzi przez LLM z użyciem Semantic Kernel
/// </summary>
public interface ILLMService
{
    /// <summary>
    /// Generuje odpowiedź na podstawie zapytania użytkownika i kontekstu z wyszukiwania
    /// </summary>
    /// <param name="userQuery">Zapytanie użytkownika</param>
    /// <param name="searchResults">Kontekst z wyszukiwania</param>
    /// <param name="options">Opcje generowania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Wygenerowana odpowiedź</returns>
    Task<LLMResponse> GenerateResponseAsync(
        string userQuery, 
        List<SearchResultItem> searchResults, 
        LLMGenerationOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Generuje odpowiedź w trybie konwersacyjnym z historią czatu
    /// </summary>
    /// <param name="userQuery">Zapytanie użytkownika</param>
    /// <param name="searchResults">Kontekst z wyszukiwania</param>
    /// <param name="conversationHistory">Historia konwersacji</param>
    /// <param name="options">Opcje generowania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Odpowiedź z kontekstem konwersacji</returns>
    Task<LLMResponse> GenerateConversationalResponseAsync(
        string userQuery,
        List<SearchResultItem> searchResults,
        List<ConversationMessage> conversationHistory,
        LLMGenerationOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Generuje odpowiedź w trybie strumieniowym (tokeny/fragmenty tekstu)
    /// </summary>
    /// <param name="userQuery">Zapytanie użytkownika</param>
    /// <param name="searchResults">Kontekst z wyszukiwania</param>
    /// <param name="conversationHistory">Historia konwersacji</param>
    /// <param name="options">Opcje</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Asynchroniczny strumień fragmentów odpowiedzi</returns>
    IAsyncEnumerable<string> GenerateConversationalResponseStreamAsync(
        string userQuery,
        List<SearchResultItem> searchResults,
        List<ConversationMessage> conversationHistory,
        LLMGenerationOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Streszcza długie dokumenty lub duże ilości kontekstu
    /// </summary>
    /// <param name="content">Treść do streszczenia</param>
    /// <param name="summaryType">Typ streszczenia</param>
    /// <param name="maxLength">Maksymalna długość streszczenia</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Streszczenie</returns>
    Task<string> SummarizeContentAsync(
        string content, 
        SummaryType summaryType = SummaryType.Bullet, 
        int maxLength = 500,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Analizuje zapytanie użytkownika i sugeruje ulepszenia
    /// </summary>
    /// <param name="userQuery">Zapytanie użytkownika</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Analiza i sugestie</returns>
    Task<QueryImprovementSuggestion> AnalyzeAndImproveQueryAsync(
        string userQuery, 
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Analizuje zapytanie użytkownika z kontekstem (ostatnie wiadomości) i sugeruje ulepszenia
    /// </summary>
    /// <param name="userQuery">Zapytanie użytkownika</param>
    /// <param name="recentMessages">Ostatnie wiadomości konwersacji (np. 5)</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Sugestia przeformułowania zapytania</returns>
    Task<QueryImprovementSuggestion> AnalyzeAndImproveQueryAsync(
        string userQuery,
        List<ConversationMessage> recentMessages,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Generuje follow-up pytania na podstawie odpowiedzi
    /// </summary>
    /// <param name="userQuery">Oryginalne zapytanie</param>
    /// <param name="generatedResponse">Wygenerowana odpowiedź</param>
    /// <param name="searchResults">Użyte wyniki wyszukiwania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista follow-up pytań</returns>
    Task<List<string>> GenerateFollowUpQuestionsAsync(
        string userQuery,
        string generatedResponse,
        List<SearchResultItem> searchResults,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Ocenia jakość wygenerowanej odpowiedzi
    /// </summary>
    /// <param name="userQuery">Oryginalne zapytanie</param>
    /// <param name="generatedResponse">Wygenerowana odpowiedź</param>
    /// <param name="searchResults">Użyte źródła</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Ocena jakości odpowiedzi</returns>
    Task<ResponseQualityAssessment> AssessResponseQualityAsync(
        string userQuery,
        string generatedResponse,
        List<SearchResultItem> searchResults,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Extraktuje kluczowe informacje z dokumentu
    /// </summary>
    /// <param name="document">Dokument do analizy</param>
    /// <param name="extractionType">Typ ekstrakcji</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Ekstraktowane informacje</returns>
    Task<DocumentInsights> ExtractDocumentInsightsAsync(
        Models.Document document,
        InsightExtractionType extractionType = InsightExtractionType.KeyPoints,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reformatuje odpowiedź do różnych formatów
    /// </summary>
    /// <param name="content">Treść do reformatowania</param>
    /// <param name="outputFormat">Docelowy format</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Przepormatowana treść</returns>
    Task<string> ReformatContentAsync(
        string content,
        OutputFormat outputFormat,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Pobiera informacje o aktualnie używanym modelu LLM
    /// </summary>
    /// <returns>Informacje o modelu</returns>
    LLMModelInfo GetModelInfo();

    /// <summary>
    /// Sprawdza dostępność i stan modelu LLM
    /// </summary>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Status modelu</returns>
    Task<LLMHealthStatus> CheckModelHealthAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Wyekstrahowanie relacji grafowych z dokumentu (np. między chunkami) przy pomocy LLM
    /// </summary>
    /// <param name="document">Dokument źródłowy (z chunkami)</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista proponowanych relacji</returns>
    Task<List<GraphRelationSuggestion>> ExtractGraphRelationshipsAsync(
        Models.Document document,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Opcje generowania odpowiedzi przez LLM
/// </summary>
public class LLMGenerationOptions
{
    /// <summary>
    /// Temperatura generowania (0.0 - 2.0)
    /// </summary>
    public double? Temperature { get; set; }

    /// <summary>
    /// Maksymalna liczba tokenów w odpowiedzi
    /// </summary>
    public int? MaxTokens { get; set; }

    /// <summary>
    /// Top-p sampling
    /// </summary>
    public double? TopP { get; set; }

    /// <summary>
    /// Frequency penalty
    /// </summary>
    public double? FrequencyPenalty { get; set; }

    /// <summary>
    /// Presence penalty
    /// </summary>
    public double? PresencePenalty { get; set; }

    /// <summary>
    /// Styl odpowiedzi
    /// </summary>
    public ResponseStyle Style { get; set; } = ResponseStyle.Informative;

    /// <summary>
    /// Język odpowiedzi
    /// </summary>
    public string Language { get; set; } = "pl";

    /// <summary>
    /// Czy dołączać źródła w odpowiedzi
    /// </summary>
    public bool IncludeSources { get; set; } = true;

    /// <summary>
    /// Czy dołączać confidence score
    /// </summary>
    public bool IncludeConfidence { get; set; } = true;

    /// <summary>
    /// Maksymalna liczba źródeł do wykorzystania
    /// </summary>
    public int MaxSources { get; set; } = 5;

    /// <summary>
    /// Prompt template do użycia
    /// </summary>
    public string? CustomPromptTemplate { get; set; }

    /// <summary>
    /// Czy używać streaming response
    /// </summary>
    public bool UseStreaming { get; set; } = false;

    // Per-request provider overrides (np. dla botów: custom-openai)
    public string? ProviderOverride { get; set; }
    public string? ModelOverride { get; set; }
    public string? BaseUrlOverride { get; set; }
    public string? ApiKeyOverride { get; set; }
}

/// <summary>
/// Odpowiedź wygenerowana przez LLM
/// </summary>
public class LLMResponse
{
    /// <summary>
    /// Wygenerowana odpowiedź
    /// </summary>
    public string Response { get; set; } = "";

    /// <summary>
    /// Confidence score (0.0 - 1.0)
    /// </summary>
    public double Confidence { get; set; }

    /// <summary>
    /// Użyte źródła
    /// </summary>
    public List<SourceReference> Sources { get; set; } = new();

    /// <summary>
    /// Metadane generowania
    /// </summary>
    public GenerationMetadata Metadata { get; set; } = new();

    /// <summary>
    /// Follow-up pytania
    /// </summary>
    public List<string> FollowUpQuestions { get; set; } = new();

    /// <summary>
    /// Ostrzeżenia lub uwagi
    /// </summary>
    public List<string> Warnings { get; set; } = new();

    /// <summary>
    /// Czy odpowiedź została skrócona
    /// </summary>
    public bool IsTruncated { get; set; }

    /// <summary>
    /// Alternatywne formaty odpowiedzi
    /// </summary>
    public Dictionary<OutputFormat, string> AlternativeFormats { get; set; } = new();
}

/// <summary>
/// Wiadomość w konwersacji
/// </summary>
public class ConversationMessage
{
    /// <summary>
    /// Rola nadawcy
    /// </summary>
    public MessageRole Role { get; set; }

    /// <summary>
    /// Treść wiadomości
    /// </summary>
    public string Content { get; set; } = "";

    /// <summary>
    /// Timestamp wiadomości
    /// </summary>
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// ID wiadomości
    /// </summary>
    public string MessageId { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// Użyte źródła (dla odpowiedzi asystenta)
    /// </summary>
    public List<SourceReference> Sources { get; set; } = new();
}

/// <summary>
/// Referencja do źródła informacji
/// </summary>
public class SourceReference
{
    public Guid DocumentId { get; set; }
    public int? StartPosition { get; set; }
    public int? EndPosition { get; set; }

    /// <summary>
    /// ID chunka/źródła
    /// </summary>
    public Guid SourceId { get; set; }

    /// <summary>
    /// Tytuł dokumentu
    /// </summary>
    public string DocumentTitle { get; set; } = "";

    /// <summary>
    /// Fragment treści
    /// </summary>
    public string ContentSnippet { get; set; } = "";

    /// <summary>
    /// Wynik podobieństwa
    /// </summary>
    public double SimilarityScore { get; set; }

    /// <summary>
    /// Typ źródła
    /// </summary>
    public string SourceType { get; set; } = "";

    /// <summary>
    /// URL lub ścieżka do źródła
    /// </summary>
    public string? SourceUrl { get; set; }
}

/// <summary>
/// Metadane procesu generowania
/// </summary>
public class GenerationMetadata
{
    /// <summary>
    /// Czas generowania
    /// </summary>
    public TimeSpan GenerationTime { get; set; }

    /// <summary>
    /// Liczba użytych tokenów
    /// </summary>
    public int TokensUsed { get; set; }

    /// <summary>
    /// Liczba tokenów w promptcie
    /// </summary>
    public int PromptTokens { get; set; }

    /// <summary>
    /// Liczba tokenów w odpowiedzi
    /// </summary>
    public int CompletionTokens { get; set; }

    /// <summary>
    /// Użyty model
    /// </summary>
    public string ModelUsed { get; set; } = "";

    /// <summary>
    /// Użyte parametry
    /// </summary>
    public LLMGenerationOptions UsedOptions { get; set; } = new();

    /// <summary>
    /// Czy odpowiedź została streamowana
    /// </summary>
    public bool WasStreamed { get; set; }
}

/// <summary>
/// Sugestie ulepszenia zapytania
/// </summary>
public class QueryImprovementSuggestion
{
    /// <summary>
    /// Oryginalne zapytanie
    /// </summary>
    public string OriginalQuery { get; set; } = "";

    /// <summary>
    /// Ulepszone zapytanie
    /// </summary>
    public string ImprovedQuery { get; set; } = "";

    /// <summary>
    /// Lista konkretnych usprawnień
    /// </summary>
    public List<string> Improvements { get; set; } = new();

    /// <summary>
    /// Dodatkowe kontekstowe pytania
    /// </summary>
    public List<string> ContextualQuestions { get; set; } = new();

    /// <summary>
    /// Przewidywana poprawa jakości wyników
    /// </summary>
    public double ExpectedImprovement { get; set; }

    // Kontekstowe pola dla pipeline
    [JsonPropertyName("entities")]
    public List<string> Entities { get; set; } = new();
    [JsonPropertyName("suggested_filters")]
    public SuggestedFilters SuggestedFilters { get; set; } = new();
    [JsonPropertyName("need_graph_expansion")]
    public bool NeedGraphExpansion { get; set; }
    [JsonPropertyName("graph_hints")]
    public GraphQueryHints GraphHints { get; set; } = new();
}

public class SuggestedFilters
{
    [JsonPropertyName("fileTypes")]
    public List<string> FileTypes { get; set; } = new();
    [JsonPropertyName("dateAfter")]
    public DateTime? DateAfter { get; set; }
    [JsonPropertyName("dateBefore")]
    public DateTime? DateBefore { get; set; }
}

public class GraphQueryHints
{
    [JsonPropertyName("maxHops")]
    public int MaxHops { get; set; } = 2;
    [JsonPropertyName("limit")]
    public int Limit { get; set; } = 20;
    [JsonPropertyName("relationTypes")]
    public List<string> RelationTypes { get; set; } = new();
}

/// <summary>
/// Ocena jakości odpowiedzi
/// </summary>
public class ResponseQualityAssessment
{
    /// <summary>
    /// Ogólny wynik jakości (0.0 - 1.0)
    /// </summary>
    public double OverallScore { get; set; }

    /// <summary>
    /// Relevance score
    /// </summary>
    public double RelevanceScore { get; set; }

    /// <summary>
    /// Completeness score
    /// </summary>
    public double CompletenessScore { get; set; }

    /// <summary>
    /// Accuracy score
    /// </summary>
    public double AccuracyScore { get; set; }

    /// <summary>
    /// Clarity score
    /// </summary>
    public double ClarityScore { get; set; }

    /// <summary>
    /// Konkretne problemy znalezione
    /// </summary>
    public List<string> Issues { get; set; } = new();

    /// <summary>
    /// Sugestie ulepszeń
    /// </summary>
    public List<string> Suggestions { get; set; } = new();

    /// <summary>
    /// Czy odpowiedź jest wiarygodna
    /// </summary>
    public bool IsReliable { get; set; }
}

/// <summary>
/// Insights z dokumentu
/// </summary>
public class DocumentInsights
{
    /// <summary>
    /// Kluczowe punkty
    /// </summary>
    public List<string> KeyPoints { get; set; } = new();

    /// <summary>
    /// Streszczenie
    /// </summary>
    public string Summary { get; set; } = "";

    /// <summary>
    /// Główne tematy
    /// </summary>
    public List<string> MainTopics { get; set; } = new();

    /// <summary>
    /// Wyekstraktowane encje
    /// </summary>
    public List<ExtractedEntity> Entities { get; set; } = new();

    /// <summary>
    /// Sentiment dokumentu
    /// </summary>
    public SentimentAnalysis Sentiment { get; set; } = new();

    /// <summary>
    /// Złożoność tekstu
    /// </summary>
    public TextComplexity Complexity { get; set; } = new();

    /// <summary>
    /// Sugerowane tagi
    /// </summary>
    public List<string> SuggestedTags { get; set; } = new();
}

/// <summary>
/// Wyekstraktowana encja
/// </summary>
public class ExtractedEntity
{
    public string Text { get; set; } = "";
    public string Type { get; set; } = "";
    public double Confidence { get; set; }
    public int StartPosition { get; set; }
    public int EndPosition { get; set; }
}

/// <summary>
/// Analiza sentymentu
/// </summary>
public class SentimentAnalysis
{
    public SentimentType Type { get; set; } = SentimentType.Neutral;
    public double Score { get; set; }
    public double Confidence { get; set; }
}

/// <summary>
/// Złożoność tekstu
/// </summary>
public class TextComplexity
{
    public ComplexityLevel Level { get; set; } = ComplexityLevel.Medium;
    public double ReadabilityScore { get; set; }
    public int AverageWordsPerSentence { get; set; }
    public int AverageSyllablesPerWord { get; set; }
}

/// <summary>
/// Informacje o modelu LLM
/// </summary>
public class LLMModelInfo
{
    public string ModelName { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Version { get; set; } = "";
    public int MaxTokens { get; set; }
    public List<string> SupportedLanguages { get; set; } = new();
    public Dictionary<string, object> Capabilities { get; set; } = new();
}

/// <summary>
/// Status zdrowia modelu LLM
/// </summary>
public class LLMHealthStatus
{
    public bool IsAvailable { get; set; }
    public TimeSpan ResponseTime { get; set; }
    public DateTime LastChecked { get; set; } = DateTime.UtcNow;
    public List<string> Issues { get; set; } = new();
    public Dictionary<string, object> Metrics { get; set; } = new();
}

/// <summary>
/// Propozycja relacji grafowej wyekstrahowanej przez LLM
/// </summary>
public class GraphRelationSuggestion
{
    /// <summary>
    /// Identyfikator węzła źródłowego (zwykle chunkId)
    /// </summary>
    public string FromChunkId { get; set; } = string.Empty;

    /// <summary>
    /// Identyfikator węzła docelowego (zwykle chunkId)
    /// </summary>
    public string ToChunkId { get; set; } = string.Empty;

    /// <summary>
    /// Typ relacji np. RELATES_TO, CAUSES, DEPENDS_ON
    /// </summary>
    public string RelationshipType { get; set; } = "RELATED_TO";

    /// <summary>
    /// Opis relacji (opcjonalny)
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Pewność (0.0-1.0)
    /// </summary>
    public double Confidence { get; set; } = 0.5;
}

#region Enums

public enum ResponseStyle
{
    Concise,
    Informative,
    Detailed,
    Academic,
    Casual,
    Technical,
    Creative
}

public enum SummaryType
{
    Bullet,
    Paragraph,
    Executive,
    Technical,
    Abstract
}

public enum OutputFormat
{
    Markdown,
    HTML,
    PlainText,
    JSON,
    Bullet,
    Table
}

public enum MessageRole
{
    User,
    Assistant,
    System
}

public enum InsightExtractionType
{
    KeyPoints,
    Summary,
    Topics,
    Entities,
    All
}

public enum SentimentType
{
    Positive,
    Negative,
    Neutral,
    Mixed
}

public enum ComplexityLevel
{
    Simple,
    Medium,
    Complex,
    VeryComplex
}

#endregion
