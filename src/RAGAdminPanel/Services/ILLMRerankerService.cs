using RAGAdminPanel.Models;

namespace RAGAdminPanel.Services;

/// <summary>
/// Interface for LLM-based reranking services
/// </summary>
public interface ILLMRerankerService
{
    /// <summary>
    /// Rerank search results using LLM for semantic relevance
    /// </summary>
    Task<List<SemanticSearchChunk>> RerankAsync(
        string query,
        List<SemanticSearchChunk> chunks,
        LLMRerankingOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Get information about the LLM reranker provider
    /// </summary>
    LLMRerankerProviderInfo GetProviderInfo();

    /// <summary>
    /// Check if the reranker service is available
    /// </summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Options for LLM-based reranking
/// </summary>
public class LLMRerankingOptions
{
    /// <summary>
    /// Maximum number of results to return
    /// </summary>
    public int MaxResults { get; set; } = 10;

    /// <summary>
    /// Temperature for LLM response. If null, provider default is used.
    /// </summary>
    public double? Temperature { get; set; }

    /// <summary>
    /// Include reasoning/explanation in the response
    /// </summary>
    public bool IncludeReasoning { get; set; } = false;

    /// <summary>
    /// Use batch processing for multiple chunks
    /// </summary>
    public bool UseBatchProcessing { get; set; } = true;

    /// <summary>
    /// Maximum batch size for processing
    /// </summary>
    public int BatchSize { get; set; } = 5;
}

/// <summary>
/// Information about LLM reranker provider
/// </summary>
public class LLMRerankerProviderInfo
{
    public string ProviderName { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public int MaxContextTokens { get; set; }
    public decimal CostPer1MInputTokens { get; set; }
    public decimal CostPer1MOutputTokens { get; set; }
    public bool SupportsBatchProcessing { get; set; }
}
