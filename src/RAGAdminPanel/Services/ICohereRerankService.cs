using RAGAdminPanel.Models;

namespace RAGAdminPanel.Services;

/// <summary>
/// Interface for Cohere's dedicated rerank API
/// </summary>
public interface ICohereRerankService
{
    /// <summary>
    /// Rerank documents using Cohere's dedicated rerank model
    /// </summary>
    Task<List<SemanticSearchChunk>> RerankAsync(
        string query,
        List<SemanticSearchChunk> chunks,
        CohereRerankOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Get information about the Cohere rerank provider
    /// </summary>
    CohereRerankProviderInfo GetProviderInfo();

    /// <summary>
    /// Check if the rerank service is available
    /// </summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Options for Cohere reranking
/// </summary>
public class CohereRerankOptions
{
    /// <summary>
    /// Maximum number of results to return
    /// </summary>
    public int TopN { get; set; } = 10;

    /// <summary>
    /// Rerank model to use (e.g., rerank-v3.5)
    /// </summary>
    public string? Model { get; set; }

    /// <summary>
    /// Maximum tokens per document (for truncation)
    /// </summary>
    public int MaxTokensPerDoc { get; set; } = 4096;

    /// <summary>
    /// Return documents in ranked order
    /// </summary>
    public bool ReturnDocuments { get; set; } = true;
}

/// <summary>
/// Information about Cohere rerank provider
/// </summary>
public class CohereRerankProviderInfo
{
    public string ProviderName { get; set; } = "Cohere";
    public string ModelName { get; set; } = string.Empty;
    public int MaxDocuments { get; set; } = 1000;
    public int MaxTokensPerDoc { get; set; } = 4096;
    public decimal CostPerSearch { get; set; }
    public bool SupportsMultilingualQueries { get; set; } = true;
}
