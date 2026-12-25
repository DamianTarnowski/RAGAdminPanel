using RAGAdminPanel.Models;
using Microsoft.AspNetCore.Components.Forms;

namespace RAGAdminPanel.Services;

/// <summary>
/// Główny serwis RAG - orchestrator całego pipeline Retrieval-Augmented Generation
/// </summary>
public interface IRAGService
{
    /// <summary>
    /// Główny endpoint RAG - odpowiada na zapytanie użytkownika używając pełnego pipeline
    /// </summary>
    /// <param name="userQuery">Zapytanie użytkownika</param>
    /// <param name="options">Opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Kompletna odpowiedź RAG</returns>
    Task<RAGResponse> QueryAsync(string userQuery, RAGOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// RAG z kontekstem konwersacji
    /// </summary>
    /// <param name="userQuery">Zapytanie użytkownika</param>
    /// <param name="conversationHistory">Historia konwersacji</param>
    /// <param name="options">Opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Odpowiedź z kontekstem konwersacji</returns>
    Task<RAGResponse> QueryWithConversationAsync(
        string userQuery,
        List<ConversationMessage> conversationHistory,
        RAGOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// RAG z konwersacją w trybie stream (zwraca strumień fragmentów odpowiedzi)
    /// </summary>
    /// <param name="userQuery">Zapytanie użytkownika</param>
    /// <param name="conversationHistory">Historia konwersacji</param>
    /// <param name="options">Opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Asynchroniczny strumień fragmentów odpowiedzi</returns>
    IAsyncEnumerable<string> QueryWithConversationStreamAsync(
        string userQuery,
        List<ConversationMessage> conversationHistory,
        RAGOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Przetwarza i dodaje dokument do systemu RAG
    /// </summary>
    /// <param name="file">Plik do przetworzenia</param>
    /// <param name="options">Opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Rezultat przetwarzania dokumentu</returns>
    Task<DocumentIngestionResult> IngestDocumentAsync(
        IBrowserFile file,
        DocumentIngestionOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Przetwarza tekst i dodaje do systemu RAG
    /// </summary>
    /// <param name="title">Tytuł dokumentu</param>
    /// <param name="content">Treść dokumentu</param>
    /// <param name="options">Opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Rezultat przetwarzania</returns>
    Task<DocumentIngestionResult> IngestTextAsync(
        string title,
        string content,
        DocumentIngestionOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Przetwarza ponownie istniejący dokument
    /// </summary>
    /// <param name="documentId">ID dokumentu</param>
    /// <param name="options">Nowe opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Rezultat ponownego przetwarzania</returns>
    Task<DocumentIngestionResult> ReprocessDocumentAsync(
        Guid documentId,
        DocumentIngestionOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Usuwa dokument z systemu RAG
    /// </summary>
    /// <param name="documentId">ID dokumentu</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>True jeśli usunięto</returns>
    Task<bool> DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pobiera informacje o dokumencie
    /// </summary>
    /// <param name="documentId">ID dokumentu</param>
    /// <param name="includeEmbeddings">Czy dołączyć embeddingi</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Informacje o dokumencie</returns>
    Task<Models.Document?> GetDocumentAsync(Guid documentId, bool includeEmbeddings = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pobiera listę wszystkich dokumentów
    /// </summary>
    /// <param name="skip">Liczba dokumentów do pominięcia</param>
    /// <param name="take">Liczba dokumentów do pobrania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista dokumentów</returns>
    Task<List<Models.Document>> GetDocumentsAsync(int skip = 0, int take = 100, CancellationToken cancellationToken = default);

    /// <summary>
    /// Wyszukuje dokumenty na podstawie zapytania
    /// </summary>
    /// <param name="query">Zapytanie wyszukiwania</param>
    /// <param name="options">Opcje wyszukiwania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Wyniki wyszukiwania</returns>
    Task<SemanticSearchResult> SearchDocumentsAsync(
        string query,
        SearchOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Analizuje zapytanie i sugeruje ulepszenia
    /// </summary>
    /// <param name="userQuery">Zapytanie użytkownika</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Analiza i sugestie</returns>
    Task<QueryAnalysisResult> AnalyzeQueryAsync(string userQuery, CancellationToken cancellationToken = default);

    /// <summary>
    /// Usuwa pojedynczy chunk/embedding po jego ID.
    /// </summary>
    Task<bool> VectorStoreDeleteChunkAsync(Guid embeddingId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pobiera statystyki systemu RAG
    /// </summary>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Statystyki systemu</returns>
    Task<RAGSystemStatistics> GetSystemStatisticsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Sprawdza stan zdrowia systemu RAG
    /// </summary>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Status systemu</returns>
    Task<RAGSystemHealth> GetSystemHealthAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Eksportuje dane systemu RAG
    /// </summary>
    /// <param name="exportOptions">Opcje eksportu</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Eksportowane dane</returns>
    Task<RAGExportResult> ExportSystemDataAsync(RAGExportOptions? exportOptions = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Importuje dane do systemu RAG
    /// </summary>
    /// <param name="importData">Dane do importu</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Rezultat importu</returns>
    Task<RAGImportResult> ImportSystemDataAsync(RAGImportData importData, CancellationToken cancellationToken = default);

    /// <summary>
    /// Uruchamia LLM, aby wyekstrahować relacje między chunkami dokumentu i zapisać je w grafie
    /// </summary>
    /// <param name="documentId">ID dokumentu</param>
    /// <param name="minConfidence">Minimalna pewność relacji, aby zapisać do grafu</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Liczba dodanych relacji</returns>
    Task<int> AutoLinkDocumentInGraphAsync(Guid documentId, double minConfidence = 0.6, CancellationToken cancellationToken = default);
}

/// <summary>
/// Opcje przetwarzania RAG
/// </summary>
public class RAGOptions
{
    /// <summary>
    /// Opcje wyszukiwania semantic
    /// </summary>
    public SearchOptions SearchOptions { get; set; } = new();

    /// <summary>
    /// Opcje generowania LLM
    /// </summary>
    public LLMGenerationOptions LLMOptions { get; set; } = new();

    /// <summary>
    /// Tryb odpowiedzi
    /// </summary>
    public RAGMode Mode { get; set; } = RAGMode.Standard;

    /// <summary>
    /// Czy używać hybrid search
    /// </summary>
    public bool UseHybridSearch { get; set; } = true;

    /// <summary>
    /// Czy generować follow-up pytania
    /// </summary>
    public bool GenerateFollowUp { get; set; } = true;

    /// <summary>
    /// Czy przeprowadzać analizę jakości odpowiedzi
    /// </summary>
    public bool AssessQuality { get; set; } = true;

    /// <summary>
    /// Poziom szczegółowości logowania
    /// </summary>
    public LogLevel LogLevel { get; set; } = LogLevel.Information;

    /// <summary>
    /// Timeout dla całego pipeline (w sekundach)
    /// </summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Czy używać cache dla wyników
    /// </summary>
    public bool UseCache { get; set; } = true;

    /// <summary>
    /// Dodatkowe metadane zapytania
    /// </summary>
    public Dictionary<string, object> QueryMetadata { get; set; } = new();

    /// <summary>
    /// Włącza bogate logowanie (szczegółowy ślad pipeline'u RAG)
    /// </summary>
    public bool EnableVerboseLogging { get; set; } = false;
}

/// <summary>
/// Opcje przetwarzania dokumentów
/// </summary>
public class DocumentIngestionOptions
{
    // Do not change the caller's options or call a provider when either flag is off.
    internal DocumentProcessingOptions EffectiveProcessingOptions() =>
        ProcessingOptions with { GenerateEmbeddings = GenerateEmbeddings && ProcessingOptions.GenerateEmbeddings };

    /// <summary>
    /// Opcje przetwarzania dokumentu
    /// </summary>
    public DocumentProcessingOptions ProcessingOptions { get; set; } = new();

    /// <summary>
    /// Czy automatycznie generować embeddingi
    /// </summary>
    public bool GenerateEmbeddings { get; set; } = true;

    /// <summary>
    /// Czy przeprowadzać analizę dokumentu
    /// </summary>
    public bool PerformAnalysis { get; set; } = false;

    /// <summary>
    /// Czy automatycznie extraktować insights
    /// </summary>
    public bool ExtractInsights { get; set; } = false;

    /// <summary>
    /// Dodatkowe metadane dokumentu
    /// </summary>
    public Dictionary<string, object> Metadata { get; set; } = new();

    /// <summary>
    /// Tagi dokumentu
    /// </summary>
    public List<string> Tags { get; set; } = new();
}

/// <summary>
/// Kompletna odpowiedź systemu RAG
/// </summary>
public class RAGResponse
{
    /// <summary>
    /// Zapytanie użytkownika
    /// </summary>
    public string UserQuery { get; set; } = "";

    /// <summary>
    /// Wygenerowana odpowiedź
    /// </summary>
    public string Response { get; set; } = "";

    /// <summary>
    /// Wyniki wyszukiwania
    /// </summary>
    public SemanticSearchResult SearchResults { get; set; } = new();

    /// <summary>
    /// Metadane generowania LLM
    /// </summary>
    public LLMResponse LLMResponse { get; set; } = new();

    /// <summary>
    /// Confidence score całej odpowiedzi
    /// </summary>
    public double OverallConfidence { get; set; }

    /// <summary>
    /// Follow-up pytania
    /// </summary>
    public List<string> FollowUpQuestions { get; set; } = new();

    /// <summary>
    /// Ocena jakości odpowiedzi
    /// </summary>
    public ResponseQualityAssessment? QualityAssessment { get; set; }

    /// <summary>
    /// Metryki wykonania
    /// </summary>
    public RAGPerformanceMetrics Performance { get; set; } = new();

    /// <summary>
    /// Ostrzeżenia lub uwagi
    /// </summary>
    public List<string> Warnings { get; set; } = new();

    /// <summary>
    /// Sugerowane poprawki zapytania
    /// </summary>
    public QueryImprovementSuggestion? QuerySuggestions { get; set; }

    /// <summary>
    /// Użyte opcje RAG
    /// </summary>
    public RAGOptions Options { get; set; } = new();

    /// <summary>
    /// Timestamp odpowiedzi
    /// </summary>
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Rezultat przetwarzania dokumentu
/// </summary>
public class DocumentIngestionResult
{
    /// <summary>
    /// ID przetworzonego dokumentu
    /// </summary>
    public Guid DocumentId { get; set; }

    /// <summary>
    /// Sukces operacji
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Wiadomość o rezultacie
    /// </summary>
    public string Message { get; set; } = "";

    /// <summary>
    /// Rezultat przetwarzania
    /// </summary>
    public DocumentProcessingResult? ProcessingResult { get; set; }

    /// <summary>
    /// Liczba wygenerowanych embeddingów
    /// </summary>
    public int EmbeddingsGenerated { get; set; }

    /// <summary>
    /// Insight z dokumentu
    /// </summary>
    public DocumentInsights? Insights { get; set; }

    /// <summary>
    /// Czas przetwarzania
    /// </summary>
    public TimeSpan ProcessingTime { get; set; }

    /// <summary>
    /// Ostrzeżenia podczas przetwarzania
    /// </summary>
    public List<string> Warnings { get; set; } = new();

    /// <summary>
    /// Błędy podczas przetwarzania
    /// </summary>
    public List<string> Errors { get; set; } = new();
}

/// <summary>
/// Rezultat analizy zapytania
/// </summary>
public class QueryAnalysisResult
{
    /// <summary>
    /// Analiza zapytania
    /// </summary>
    public QueryAnalysis Analysis { get; set; } = new();

    /// <summary>
    /// Sugestie ulepszenia
    /// </summary>
    public QueryImprovementSuggestion Suggestions { get; set; } = new();

    /// <summary>
    /// Przewidywana jakość wyników
    /// </summary>
    public double PredictedQuality { get; set; }

    /// <summary>
    /// Rekomendowane opcje wyszukiwania
    /// </summary>
    public SearchOptions RecommendedSearchOptions { get; set; } = new();
}

/// <summary>
/// Statystyki systemu RAG
/// </summary>
public class RAGSystemStatistics
{
    /// <summary>
    /// Statystyki vector store
    /// </summary>
    public VectorStoreStatistics VectorStore { get; set; } = new();

    /// <summary>
    /// Statystyki LLM
    /// </summary>
    public LLMStatistics LLM { get; set; } = new();

    /// <summary>
    /// Statystyki wyszukiwania
    /// </summary>
    public SearchStatistics Search { get; set; } = new();

    /// <summary>
    /// Ogólne metryki użytkowania
    /// </summary>
    public UsageStatistics Usage { get; set; } = new();

    /// <summary>
    /// Czas ostatniej aktualizacji
    /// </summary>
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Stan zdrowia systemu RAG
/// </summary>
public class RAGSystemHealth
{
    /// <summary>
    /// Ogólny stan systemu
    /// </summary>
    public HealthStatus OverallStatus { get; set; } = HealthStatus.Healthy;

    /// <summary>
    /// Stan bazy danych
    /// </summary>
    public DatabaseHealthStatus DatabaseHealth { get; set; } = new();

    /// <summary>
    /// Stan modelu LLM
    /// </summary>
    public LLMHealthStatus LLMHealth { get; set; } = new();

    /// <summary>
    /// Stan embedding service
    /// </summary>
    public ServiceHealthStatus EmbeddingHealth { get; set; } = new();

    /// <summary>
    /// Problemy systemowe
    /// </summary>
    public List<HealthIssue> Issues { get; set; } = new();

    /// <summary>
    /// Czas sprawdzenia
    /// </summary>
    public DateTime CheckedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Uptime systemu
    /// </summary>
    public TimeSpan Uptime { get; set; }
}

/// <summary>
/// Metryki wydajności RAG
/// </summary>
public class RAGPerformanceMetrics
{
    /// <summary>
    /// Całkowity czas odpowiedzi
    /// </summary>
    public TimeSpan TotalResponseTime { get; set; }

    /// <summary>
    /// Czas wyszukiwania
    /// </summary>
    public TimeSpan SearchTime { get; set; }

    /// <summary>
    /// Czas generowania LLM
    /// </summary>
    public TimeSpan LLMGenerationTime { get; set; }

    /// <summary>
    /// Czas embedding query
    /// </summary>
    public TimeSpan EmbeddingTime { get; set; }

    /// <summary>
    /// Liczba przetworzonych dokumentów
    /// </summary>
    public int DocumentsSearched { get; set; }

    /// <summary>
    /// Liczba użytych tokenów
    /// </summary>
    public int TokensUsed { get; set; }

    /// <summary>
    /// Czy użyto cache
    /// </summary>
    public bool CacheHit { get; set; }

    /// <summary>
    /// Dodatkowe metryki
    /// </summary>
    public Dictionary<string, double> AdditionalMetrics { get; set; } = new();
}

/// <summary>
/// Opcje eksportu danych RAG
/// </summary>
public class RAGExportOptions
{
    /// <summary>
    /// Czy eksportować dokumenty
    /// </summary>
    public bool IncludeDocuments { get; set; } = true;

    /// <summary>
    /// Czy eksportować embeddingi
    /// </summary>
    public bool IncludeEmbeddings { get; set; } = false;

    /// <summary>
    /// Czy eksportować statystyki
    /// </summary>
    public bool IncludeStatistics { get; set; } = true;

    /// <summary>
    /// Format eksportu
    /// </summary>
    public ExportFormat Format { get; set; } = ExportFormat.JSON;

    /// <summary>
    /// Zakres dat dokumentów
    /// </summary>
    public DateRange? DateRange { get; set; }

    /// <summary>
    /// Filtry dokumentów
    /// </summary>
    public Dictionary<string, object> Filters { get; set; } = new();
}

/// <summary>
/// Rezultat eksportu
/// </summary>
public class RAGExportResult
{
    /// <summary>
    /// Sukces operacji
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Ścieżka do pliku eksportu
    /// </summary>
    public string? ExportFilePath { get; set; }

    /// <summary>
    /// Rozmiar eksportu w bajtach
    /// </summary>
    public long SizeBytes { get; set; }

    /// <summary>
    /// Liczba eksportowanych dokumentów
    /// </summary>
    public int DocumentCount { get; set; }

    /// <summary>
    /// Czas eksportu
    /// </summary>
    public TimeSpan ExportTime { get; set; }

    /// <summary>
    /// Błędy podczas eksportu
    /// </summary>
    public List<string> Errors { get; set; } = new();
}

/// <summary>
/// Dane do importu
/// </summary>
public class RAGImportData
{
    /// <summary>
    /// Ścieżka do pliku importu
    /// </summary>
    public string FilePath { get; set; } = "";

    /// <summary>
    /// Format importu
    /// </summary>
    public ExportFormat Format { get; set; } = ExportFormat.JSON;

    /// <summary>
    /// Czy nadpisywać istniejące dokumenty
    /// </summary>
    public bool OverwriteExisting { get; set; } = false;

    /// <summary>
    /// Czy walidować dane przed importem
    /// </summary>
    public bool ValidateData { get; set; } = true;
}

/// <summary>
/// Rezultat importu
/// </summary>
public class RAGImportResult
{
    /// <summary>
    /// Sukces operacji
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Liczba zaimportowanych dokumentów
    /// </summary>
    public int DocumentsImported { get; set; }

    /// <summary>
    /// Liczba przetworzonych embeddingów
    /// </summary>
    public int EmbeddingsImported { get; set; }

    /// <summary>
    /// Czas importu
    /// </summary>
    public TimeSpan ImportTime { get; set; }

    /// <summary>
    /// Błędy podczas importu
    /// </summary>
    public List<string> Errors { get; set; } = new();

    /// <summary>
    /// Ostrzeżenia podczas importu
    /// </summary>
    public List<string> Warnings { get; set; } = new();
}

#region Supporting Types

/// <summary>
/// Tryb działania RAG
/// </summary>
public enum RAGMode
{
    /// <summary>
    /// Standardowy tryb
    /// </summary>
    Standard,

    /// <summary>
    /// Tryb szybkiej odpowiedzi
    /// </summary>
    Fast,

    /// <summary>
    /// Tryb dokładnej analizy
    /// </summary>
    Thorough,

    /// <summary>
    /// Tryb konwersacyjny
    /// </summary>
    Conversational,

    /// <summary>
    /// Tryb analityczny
    /// </summary>
    Analytical
}

/// <summary>
/// Stan zdrowia systemu
/// </summary>
public enum HealthStatus
{
    Healthy,
    Warning,
    Critical,
    Unknown
}

/// <summary>
/// Format eksportu/importu
/// </summary>
public enum ExportFormat
{
    JSON,
    XML,
    CSV,
    Parquet
}

/// <summary>
/// Status zdrowia serwisu
/// </summary>
public class ServiceHealthStatus
{
    public bool IsAvailable { get; set; }
    public TimeSpan ResponseTime { get; set; }
    public DateTime LastChecked { get; set; }
    public List<string> Issues { get; set; } = new();
}

/// <summary>
/// Problem zdrowotny systemu
/// </summary>
public class HealthIssue
{
    public string Component { get; set; } = "";
    public string Description { get; set; } = "";
    public HealthStatus Severity { get; set; }
    public DateTime DetectedAt { get; set; }
}

/// <summary>
/// Zakres dat
/// </summary>
public class DateRange
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }
}

/// <summary>
/// Statystyki LLM
/// </summary>
public class LLMStatistics
{
    public int TotalQueries { get; set; }
    public int TotalTokensUsed { get; set; }
    public double AverageResponseTime { get; set; }
    public double AverageConfidence { get; set; }
    public Dictionary<string, int> QueryTypes { get; set; } = new();
}

/// <summary>
/// Statystyki wyszukiwania
/// </summary>
public class SearchStatistics
{
    public int TotalSearches { get; set; }
    public double AverageSearchTime { get; set; }
    public double AverageResultCount { get; set; }
    public Dictionary<string, int> SearchTypes { get; set; } = new();
}

/// <summary>
/// Statystyki użytkowania
/// </summary>
public class UsageStatistics
{
    public int TotalSessions { get; set; }
    public int TotalQueries { get; set; }
    public int DocumentsProcessed { get; set; }
    public DateTime SystemStartTime { get; set; }
    public Dictionary<string, object> CustomMetrics { get; set; } = new();
}

#endregion
