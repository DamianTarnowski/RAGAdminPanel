using RAGAdminPanel.Models;

namespace RAGAdminPanel.Services;

/// <summary>
/// Interface for graph database operations in RAG system
/// </summary>
public interface IGraphDatabaseService
{
    /// <summary>Whether this instance has the server settings required to use the graph.</summary>
    bool IsConfigured { get; }
    bool ConsoleEnabled { get; }

    /// <summary>
    /// Dodaje dokument jako węzeł w grafie
    /// </summary>
    Task<bool> AddDocumentNodeAsync(Document document, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dodaje chunk jako węzeł w grafie i łączy z dokumentem
    /// </summary>
    Task<bool> AddChunkNodeAsync(string chunkId, string documentId, string content, Dictionary<string, object>? metadata = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tworzy relację między węzłami
    /// </summary>
    Task<bool> CreateRelationshipAsync(string fromNodeId, string toNodeId, string relationshipType, Dictionary<string, object>? properties = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Wyszukuje powiązane węzły na podstawie semantyki
    /// </summary>
    Task<List<GraphNode>> FindRelatedNodesAsync(string nodeId, int maxDepth = 2, CancellationToken cancellationToken = default);

    /// <summary>
    /// Wykonuje zapytanie Cypher
    /// </summary>
    Task<GraphQueryResult> ExecuteCypherQueryAsync(string cypherQuery, Dictionary<string, object>? parameters = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Analizuje powiązania dokumentów
    /// </summary>
    Task<List<DocumentRelationship>> AnalyzeDocumentRelationshipsAsync(string documentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Buduje graf wiedzy na podstawie zawartości dokumentów
    /// </summary>
    Task<bool> BuildKnowledgeGraphAsync(List<Document> documents, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pobiera statystyki grafu
    /// </summary>
    Task<GraphStatistics> GetGraphStatisticsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Sprawdza połączenie z bazą grafową
    /// </summary>
    Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Czyści graf (usuwa wszystkie węzły i relacje)
    /// </summary>
    Task<bool> ClearGraphAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Usuwa dokument (i jego chunki/relacje) z grafu po ID dokumentu
    /// </summary>
    /// <param name="documentId">ID dokumentu (Guid.ToString)</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Liczba usuniętych węzłów</returns>
    Task<int> DeleteDocumentAsync(string documentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Usuwa wiele dokumentów z grafu (batch)
    /// </summary>
    /// <param name="documentIds">Kolekcja ID dokumentów</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Łączna liczba usuniętych węzłów</returns>
    Task<int> DeleteDocumentsAsync(IEnumerable<string> documentIds, CancellationToken cancellationToken = default);
}

/// <summary>
/// Węzeł w grafie
/// </summary>
public class GraphNode
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public Dictionary<string, object> Properties { get; set; } = new();
    public List<GraphRelationship> Relationships { get; set; } = new();
}

/// <summary>
/// Relacja w grafie
/// </summary>
public class GraphRelationship
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string FromNodeId { get; set; } = string.Empty;
    public string ToNodeId { get; set; } = string.Empty;
    public Dictionary<string, object> Properties { get; set; } = new();
}

/// <summary>
/// Wynik zapytania do grafu
/// </summary>
public class GraphQueryResult
{
    public List<Dictionary<string, object>> Records { get; set; } = new();
    public List<string> Columns { get; set; } = new();
    public TimeSpan ExecutionTime { get; set; }
    public int TotalRecords { get; set; }
    public string? Summary { get; set; }
    public bool Failed { get; init; }
}

/// <summary>
/// Relacja między dokumentami
/// </summary>
public class DocumentRelationship
{
    public string FromDocumentId { get; set; } = string.Empty;
    public string ToDocumentId { get; set; } = string.Empty;
    public string RelationshipType { get; set; } = string.Empty;
    public double Strength { get; set; }
    public string Description { get; set; } = string.Empty;
    public List<string> SharedConcepts { get; set; } = new();
}

/// <summary>
/// Statystyki grafu
/// </summary>
public class GraphStatistics
{
    public bool Loaded { get; set; }
    public int TotalNodes { get; set; }
    public int TotalRelationships { get; set; }
    public int DocumentNodes { get; set; }
    public int ChunkNodes { get; set; }
    public int ConceptNodes { get; set; }
    public Dictionary<string, int> NodeTypeCount { get; set; } = new();
    public Dictionary<string, int> RelationshipTypeCount { get; set; } = new();
    public TimeSpan LastUpdated { get; set; }
}

