using RAGAdminPanel.Data;
using RAGAdminPanel.Models;

namespace RAGAdminPanel.Services;

/// <summary>
/// Serwis do zaawansowanego semantic search z rerankingiem
/// </summary>
public interface ISemanticSearchService
{
    /// <summary>
    /// Wykonuje semantic search dla zapytania tekstowego
    /// </summary>
    /// <param name="query">Zapytanie użytkownika</param>
    /// <param name="options">Opcje wyszukiwania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Wyniki wyszukiwania z metadanymi</returns>
    Task<SemanticSearchResult> SearchAsync(string query, SearchOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Wyszukuje podobne dokumenty dla podanego embedding wektora
    /// </summary>
    /// <param name="queryEmbedding">Wektor zapytania</param>
    /// <param name="options">Opcje wyszukiwania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Wyniki wyszukiwania</returns>
    Task<SemanticSearchResult> SearchByEmbeddingAsync(float[] queryEmbedding, SearchOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Hybrydowe wyszukiwanie łączące semantic search z full-text search
    /// </summary>
    /// <param name="query">Zapytanie użytkownika</param>
    /// <param name="options">Opcje wyszukiwania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Połączone wyniki wyszukiwania</returns>
    Task<SemanticSearchResult> HybridSearchAsync(string query, SearchOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Wyszukuje podobne dokumenty do podanego dokumentu
    /// </summary>
    /// <param name="documentId">ID dokumentu referencyjnego</param>
    /// <param name="options">Opcje wyszukiwania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Podobne dokumenty</returns>
    Task<SemanticSearchResult> FindSimilarDocumentsAsync(Guid documentId, SearchOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Rerankuje wyniki wyszukiwania używając dodatkowych kryteriów
    /// </summary>
    /// <param name="originalResults">Oryginalne wyniki</param>
    /// <param name="query">Oryginalne zapytanie</param>
    /// <param name="rerankingStrategy">Strategia rerankingu</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Przeranking wyniki</returns>
    Task<List<SearchResultItem>> RerankResultsAsync(
        List<SearchResultItem> originalResults, 
        string query, 
        RerankingStrategy rerankingStrategy = RerankingStrategy.Semantic,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Pobiera sugerowane zapytania na podstawie częściowego tekstu
    /// </summary>
    /// <param name="partialQuery">Częściowe zapytanie</param>
    /// <param name="maxSuggestions">Maksymalna liczba sugestii</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista sugerowanych zapytań</returns>
    Task<List<string>> GetQuerySuggestionsAsync(string partialQuery, int maxSuggestions = 5, CancellationToken cancellationToken = default);

    /// <summary>
    /// Analizuje zapytanie użytkownika i zwraca insights
    /// </summary>
    /// <param name="query">Zapytanie do analizy</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Analiza zapytania</returns>
    Task<QueryAnalysis> AnalyzeQueryAsync(string query, CancellationToken cancellationToken = default);
}

/// <summary>
/// Opcje wyszukiwania semantic search
/// </summary>
public class SearchOptions
{
    /// <summary>Disable query rewriting for direct retrieval without a chat model.</summary>
    public bool RewriteQuery { get; set; } = true;

    internal bool OnePassagePerDocument { get; private set; }

    internal SearchOptions ForHybridRanking()
    {
        var copy = (SearchOptions)MemberwiseClone();
        copy.OnePassagePerDocument = true;
        copy.IncludeContext = false;
        return copy;
    }

    /// <summary>
    /// Próg podobieństwa (0.0 - 1.0)
    /// </summary>
    public double SimilarityThreshold { get; set; } = 0.7;

    /// <summary>
    /// Maksymalna liczba wyników
    /// </summary>
    public int MaxResults { get; set; } = 10;

    /// <summary>
    /// Model embeddingu do filtrowania
    /// </summary>
    public string? EmbeddingModel { get; set; }

    /// <summary>
    /// Filtry typu dokumentu
    /// </summary>
    public List<string> DocumentTypes { get; set; } = new();

    /// <summary>
    /// Filtry dat (dokumenty nowsze niż)
    /// </summary>
    public DateTime? CreatedAfter { get; set; }

    /// <summary>
    /// Czy używać rerankingu
    /// </summary>
    public bool UseReranking { get; set; } = true;

    /// <summary>
    /// Strategia rerankingu
    /// </summary>
    public RerankingStrategy RerankingStrategy { get; set; } = RerankingStrategy.Semantic;

    /// <summary>
    /// Czy dołączać kontekst z sąsiednich chunków
    /// </summary>
    public bool IncludeContext { get; set; } = true;

    /// <summary>
    /// Liczba sąsiednich chunków do dołączenia
    /// </summary>
    public int ContextChunks { get; set; } = 1;

    /// <summary>
    /// Waga dla semantic search vs full-text search w hybrydowym wyszukiwaniu
    /// </summary>
    public double SemanticWeight { get; set; } = 0.7;

    /// <summary>
    /// Strategia fuzji wyników hybrydowych (Weighted/RRF)
    /// </summary>
    public FusionStrategy FusionStrategy { get; set; } = FusionStrategy.Weighted;

    /// <summary>
    /// Parametr K dla RRF (Reciprocal Rank Fusion). Im większy, tym mniejszy wpływ różnic w rankach.
    /// </summary>
    public int RrfK { get; set; } = 60;

    /// <summary>
    /// Dodatkowe metadane do uwzględnienia w wyszukiwaniu
    /// </summary>
    public Dictionary<string, object> MetadataFilters { get; set; } = new();

    /// <summary>
    /// Ograniczenie wyników do dokumentów przypiętych do konkretnego bota
    /// </summary>
    public Guid? BotId { get; set; }

    /// <summary>
    /// Filtr: dozwolone typy plików (np. pdf, docx)
    /// </summary>
    public List<string> FileTypes { get; set; } = new();

    /// <summary>
    /// Filtr: tytuł zawiera (dowolny z)
    /// </summary>
    public List<string> TitleIncludes { get; set; } = new();

    /// <summary>
    /// Filtr: dokumenty utworzone po dacie
    /// </summary>
    public DateTime? DocCreatedAfter { get; set; }

    /// <summary>
    /// Filtr: dokumenty utworzone przed datą
    /// </summary>
    public DateTime? DocCreatedBefore { get; set; }

    /// <summary>
    /// Włącza bogate logowanie (szczegółowy ślad etapu wyszukiwania)
    /// </summary>
    public bool EnableVerboseLogging { get; set; } = false;
}

/// <summary>
/// Wynik wyszukiwania semantic search
/// </summary>
public class SemanticSearchResult
{
    /// <summary>
    /// Lista wyników wyszukiwania
    /// </summary>
    public List<SearchResultItem> Results { get; set; } = new();

    /// <summary>
    /// Oryginalne zapytanie
    /// </summary>
    public string Query { get; set; } = "";

    /// <summary>
    /// Całkowity czas wyszukiwania
    /// </summary>
    public TimeSpan SearchTime { get; set; }

    /// <summary>
    /// Liczba znalezionych wyników przed filtrowaniem
    /// </summary>
    public int TotalFound { get; set; }

    /// <summary>
    /// Użyte opcje wyszukiwania
    /// </summary>
    public SearchOptions Options { get; set; } = new();

    /// <summary>
    /// Metadane wyszukiwania
    /// </summary>
    public SearchMetadata Metadata { get; set; } = new();

    /// <summary>
    /// Sugerowane zapytania
    /// </summary>
    public List<string> SuggestedQueries { get; set; } = new();
}

/// <summary>
/// Pojedynczy wynik wyszukiwania
/// </summary>
public class SearchResultItem
{
    public int? StartPosition { get; set; }
    public int? EndPosition { get; set; }

    internal static SearchResultItem FromVector(SimilaritySearchResult searchResult) => new()
    {
        Id = searchResult.Id,
        DocumentId = searchResult.DocumentId,
        DocumentTitle = searchResult.DocumentTitle,
        Content = searchResult.Content,
        StartPosition = searchResult.StartPosition,
        EndPosition = searchResult.EndPosition,
        SimilarityScore = searchResult.SimilarityScore,
        ChunkIndex = searchResult.ChunkIndex,
        EmbeddingModel = searchResult.EmbeddingModel,
        DocumentType = searchResult.DocumentType,
        CreatedAt = searchResult.CreatedAt,
        MatchInfo = new MatchInfo
        {
            MatchType = Services.MatchType.Semantic,
            Confidence = searchResult.SimilarityScore
        }
    };


    internal SearchResultItem CopyForRanking()
    {
        var copy = (SearchResultItem)MemberwiseClone();
        copy.Metadata = new(Metadata);
        copy.Highlights = [.. Highlights];
        copy.MatchInfo = new()
        {
            MatchType = MatchInfo.MatchType,
            Confidence = MatchInfo.Confidence,
            MatchedKeywords = [.. MatchInfo.MatchedKeywords]
        };
        return copy;
    }

    /// <summary>
    /// ID chunka/embeddingu
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// ID dokumentu
    /// </summary>
    public Guid DocumentId { get; set; }

    /// <summary>
    /// Tytuł dokumentu
    /// </summary>
    public string DocumentTitle { get; set; } = "";

    /// <summary>
    /// Treść chunka
    /// </summary>
    public string Content { get; set; } = "";

    /// <summary>
    /// Rozszerzony kontekst (z sąsiednich chunków)
    /// </summary>
    public string? ExtendedContext { get; set; }

    /// <summary>
    /// Wynik podobieństwa (0.0 - 1.0)
    /// </summary>
    public double SimilarityScore { get; set; }

    /// <summary>
    /// Wynik po rerankingu
    /// </summary>
    public double? RerankScore { get; set; }

    /// <summary>
    /// Indeks chunka w dokumencie
    /// </summary>
    public int ChunkIndex { get; set; }

    /// <summary>
    /// Model embeddingu użyty
    /// </summary>
    public string EmbeddingModel { get; set; } = "";

    /// <summary>
    /// Typ dokumentu
    /// </summary>
    public string DocumentType { get; set; } = "";

    /// <summary>
    /// Data utworzenia dokumentu
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Podświetlone fragmenty tekstu
    /// </summary>
    public List<string> Highlights { get; set; } = new();

    /// <summary>
    /// Dodatkowe metadane
    /// </summary>
    public Dictionary<string, object> Metadata { get; set; } = new();

    /// <summary>
    /// Informacje o dopasowaniu
    /// </summary>
    public MatchInfo MatchInfo { get; set; } = new();
}

/// <summary>
/// Metadane wyszukiwania
/// </summary>
public class SearchMetadata
{
    /// <summary>
    /// Czas generowania embeddingu zapytania
    /// </summary>
    public TimeSpan EmbeddingTime { get; set; }

    /// <summary>
    /// Czas wyszukiwania w bazie
    /// </summary>
    public TimeSpan DatabaseTime { get; set; }

    /// <summary>
    /// Czas rerankingu
    /// </summary>
    public TimeSpan RerankingTime { get; set; }

    /// <summary>
    /// Używana strategia wyszukiwania
    /// </summary>
    public string SearchStrategy { get; set; } = "";

    /// <summary>
    /// Informacje o użytym modelu
    /// </summary>
    public string UsedEmbeddingModel { get; set; } = "";

    /// <summary>
    /// Czy użyto cache
    /// </summary>
    public bool UsedCache { get; set; }

    // Dodatkowe metryki hybrydowe/diagnostyczne
    public double FullTextRankMin { get; set; }
    public double FullTextRankMax { get; set; }
    public double SemanticWeightUsed { get; set; }
    public string FusionStrategyUsed { get; set; } = "";
    public int RrfKUsed { get; set; }
}

/// <summary>
/// Informacje o dopasowaniu
/// </summary>
public class MatchInfo
{
    /// <summary>
    /// Typ dopasowania
    /// </summary>
    public MatchType MatchType { get; set; } = MatchType.Semantic;

    /// <summary>
    /// Słowa kluczowe które pasowały
    /// </summary>
    public List<string> MatchedKeywords { get; set; } = new();

    /// <summary>
    /// Confidence score
    /// </summary>
    public double Confidence { get; set; }
}

/// <summary>
/// Analiza zapytania użytkownika
/// </summary>
public class QueryAnalysis
{
    /// <summary>
    /// Oryginalne zapytanie
    /// </summary>
    public string OriginalQuery { get; set; } = "";

    /// <summary>
    /// Wyekstraktowane słowa kluczowe
    /// </summary>
    public List<string> Keywords { get; set; } = new();

    /// <summary>
    /// Przewidywane intencje zapytania
    /// </summary>
    public List<QueryIntent> Intents { get; set; } = new();

    /// <summary>
    /// Sugerowane przeformułowania zapytania
    /// </summary>
    public List<string> SuggestedRephrasings { get; set; } = new();

    /// <summary>
    /// Złożoność zapytania
    /// </summary>
    public QueryComplexity Complexity { get; set; } = QueryComplexity.Simple;

    /// <summary>
    /// Przewidywana liczba wyników
    /// </summary>
    public int ExpectedResultCount { get; set; }
}

/// <summary>
/// Strategia rerankingu wyników
/// </summary>
public enum RerankingStrategy
{
    /// <summary>
    /// Tylko similarity score
    /// </summary>
    None,

    /// <summary>
    /// Semantic reranking
    /// </summary>
    Semantic,

    /// <summary>
    /// Reranking na podstawie popularności
    /// </summary>
    Popularity,

    /// <summary>
    /// Reranking na podstawie recency
    /// </summary>
    Recency,

    /// <summary>
    /// Kombinowany reranking
    /// </summary>
    Combined,

    /// <summary>
    /// LLM-based reranking (OpenAI, Claude, Gemini, Grok)
    /// </summary>
    LLM,

    /// <summary>
    /// Cohere Rerank API
    /// </summary>
    Cohere
}

/// <summary>
/// Strategia łączenia wyników hybrydowych
/// </summary>
public enum FusionStrategy
{
    Weighted,
    RRF
}

/// <summary>
/// Typ dopasowania w wyszukiwaniu
/// </summary>
public enum MatchType
{
    Semantic,
    Keyword,
    Hybrid,
    Contextual
}

/// <summary>
/// Intencja zapytania
/// </summary>
public enum QueryIntent
{
    Search,
    Question,
    Comparison,
    Definition,
    HowTo,
    Factual,
    Other
}

/// <summary>
/// Złożoność zapytania
/// </summary>
public enum QueryComplexity
{
    Simple,
    Medium,
    Complex,
    VeryComplex
}
