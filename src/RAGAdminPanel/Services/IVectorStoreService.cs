using RAGAdminPanel.Data;
using RAGAdminPanel.Data.Entities;
using RAGAdminPanel.Models;

namespace RAGAdminPanel.Services;

/// <summary>
/// Serwis do zarządzania vector store (PostgreSQL + pgvector)
/// </summary>
public interface IVectorStoreService
{
    Task<List<SimilaritySearchResult>> SearchByOptionsAsync(
        float[] queryEmbedding, SearchOptions options, int? efSearchOverride, CancellationToken cancellationToken = default);

    Task<List<Models.Document>> SearchDocumentsAsync(
        string query, SearchOptions options, CancellationToken cancellationToken = default);

    #region Document Operations
    
    /// <summary>
    /// Zapisuje dokument do bazy danych
    /// </summary>
    /// <param name="document">Dokument do zapisania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>ID zapisanego dokumentu</returns>
    Task<Guid> StoreDocumentAsync(Models.Document document, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Pobiera dokument z bazy danych
    /// </summary>
    /// <param name="documentId">ID dokumentu</param>
    /// <param name="includeEmbeddings">Czy dołączyć embeddingi</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Dokument lub null</returns>
    Task<Models.Document?> GetDocumentAsync(Guid documentId, bool includeEmbeddings = false, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Pobiera wszystkie dokumenty
    /// </summary>
    /// <param name="skip">Liczba dokumentów do pominięcia</param>
    /// <param name="take">Liczba dokumentów do pobrania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista dokumentów</returns>
    Task<List<Models.Document>> GetDocumentsAsync(int skip = 0, int take = 100, CancellationToken cancellationToken = default);

    /// <summary>Load recent documents and their original chunks without downloading embedding vectors.</summary>
    Task<List<Models.Document>> GetDocumentsForGraphAsync(int take, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Usuwa dokument z bazy danych
    /// </summary>
    /// <param name="documentId">ID dokumentu</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>True jeśli usunięto</returns>
    Task<bool> DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Aktualizuje dokument w bazie danych
    /// </summary>
    /// <param name="document">Dokument do aktualizacji</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>True jeśli zaktualizowano</returns>
    Task<bool> UpdateDocumentAsync(Models.Document document, CancellationToken cancellationToken = default);

    Task<bool> ReplaceDocumentIndexAsync(Models.Document document, CancellationToken cancellationToken = default);
    
    #endregion

    #region Embedding Operations
    
    /// <summary>
    /// Zapisuje embeddingi do bazy danych
    /// </summary>
    /// <param name="documentId">ID dokumentu</param>
    /// <param name="chunks">Chunki z embeddingami</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Liczba zapisanych embeddingów</returns>
    Task<int> StoreEmbeddingsAsync(Guid documentId, List<TextChunk> chunks, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Pobiera embeddingi dla dokumentu
    /// </summary>
    /// <param name="documentId">ID dokumentu</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista embeddingów</returns>
    Task<List<DocumentEmbeddingEntity>> GetDocumentEmbeddingsAsync(Guid documentId, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Wyszukuje podobne embeddingi w bazie wektorowej
    /// </summary>
    /// <param name="queryEmbedding">Wektor zapytania</param>
    /// <param name="threshold">Próg podobieństwa (0.0 - 1.0)</param>
    /// <param name="maxResults">Maksymalna liczba wyników</param>
    /// <param name="embeddingModel">Model embeddingu do filtrowania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista podobnych embeddingów z wynikami podobieństwa</returns>
    Task<List<SimilaritySearchResult>> SearchSimilarAsync(
        float[] queryEmbedding, 
        double threshold = 0.7, 
        int maxResults = 10, 
        string? embeddingModel = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Wyszukiwanie podobnych embeddingów z możliwością nadpisania ef_search
    /// </summary>
    Task<List<SimilaritySearchResult>> SearchSimilarAsync(
        float[] queryEmbedding,
        double threshold,
        int maxResults,
        string? embeddingModel,
        int? efSearchOverride,
        CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Wyszukiwanie podobnych embeddingów ograniczone do dokumentów przypiętych do konkretnego bota
    /// </summary>
    Task<List<SimilaritySearchResult>> SearchSimilarForBotAsync(
        Guid botId,
        float[] queryEmbedding,
        double threshold = 0.7,
        int maxResults = 10,
        string? embeddingModel = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Wyszukiwanie podobnych embeddingów dla bota z możliwością nadpisania ef_search
    /// </summary>
    Task<List<SimilaritySearchResult>> SearchSimilarForBotAsync(
        Guid botId,
        float[] queryEmbedding,
        double threshold,
        int maxResults,
        string? embeddingModel,
        int? efSearchOverride,
        CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Usuwa wszystkie embeddingi dla dokumentu
    /// </summary>
    /// <param name="documentId">ID dokumentu</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Liczba usuniętych embeddingów</returns>
    Task<int> DeleteDocumentEmbeddingsAsync(Guid documentId, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Usuwa pojedynczy embedding/chunk po jego ID.
    /// </summary>
    Task<bool> DeleteChunkAsync(Guid embeddingId, CancellationToken cancellationToken = default);
    
    #endregion

    #region Statistics and Health
    
    /// <summary>
    /// Pobiera statystyki vector store
    /// </summary>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Statystyki</returns>
    Task<VectorStoreStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Sprawdza stan połączenia z bazą danych
    /// </summary>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Informacje o stanie</returns>
    Task<DatabaseHealthStatus> GetHealthStatusAsync(CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Wykonuje pełnotekstowe wyszukiwanie w dokumentach
    /// </summary>
    /// <param name="query">Zapytanie tekstowe</param>
    /// <param name="limit">Maksymalna liczba wyników</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista dokumentów</returns>
    Task<List<Models.Document>> SearchDocumentsAsync(string query, int limit = 10, CancellationToken cancellationToken = default);
    
    #endregion

    #region Batch Operations
    
    /// <summary>
    /// Zapisuje wiele dokumentów jednocześnie
    /// </summary>
    /// <param name="documents">Lista dokumentów</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista ID zapisanych dokumentów</returns>
    Task<List<Guid>> StoreBatchDocumentsAsync(List<Models.Document> documents, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Przebudowuje indeksy wektorowe
    /// </summary>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>True jeśli przebudowano</returns>
    Task<bool> RebuildVectorIndexesAsync(CancellationToken cancellationToken = default);
    
    #endregion
}

/// <summary>
/// Statystyki vector store
/// </summary>
public class VectorStoreStatistics
{
    public int TotalDocuments { get; set; }
    public int TotalEmbeddings { get; set; }
    public long DatabaseSizeBytes { get; set; }
    public Dictionary<string, int> DocumentsByType { get; set; } = new();
    public Dictionary<string, int> EmbeddingsByModel { get; set; } = new();
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
    public TimeSpan AverageQueryTime { get; set; }
    public int IndexedVectors { get; set; }
}

/// <summary>
/// Status połączenia z bazą danych
/// </summary>
public class DatabaseHealthStatus
{
    public bool IsConnected { get; set; }
    public bool IsPgVectorAvailable { get; set; }
    public string PostgreSQLVersion { get; set; } = "";
    public string PgVectorVersion { get; set; } = "";
    public DateTime CheckedAt { get; set; } = DateTime.UtcNow;
    public TimeSpan ResponseTime { get; set; }
    public List<string> Issues { get; set; } = new();
}
