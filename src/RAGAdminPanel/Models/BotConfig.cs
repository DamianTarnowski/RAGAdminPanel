namespace RAGAdminPanel.Models;

public class BotConfig
{
    // LLM
    public string? LlmProvider { get; set; }
    public string? LlmModel { get; set; }
    public string? LlmBaseUrl { get; set; }
    public string? LlmApiKey { get; set; }
    public double? Temperature { get; set; }
    public int? MaxTokens { get; set; }
    public double? TopP { get; set; }
    public double? FrequencyPenalty { get; set; }
    public double? PresencePenalty { get; set; }
    public string? Language { get; set; }
    public bool? IncludeSources { get; set; }
    public bool? IncludeConfidence { get; set; }

    // RAG / Search
    public bool? UseHybridSearch { get; set; }
    public double? SemanticWeight { get; set; }
    public double? SimilarityThreshold { get; set; }
    public int? MaxResults { get; set; }
    public bool? IncludeContext { get; set; }
    public int? ContextChunks { get; set; }
    public string? EmbeddingModelFilter { get; set; }
    public string? RerankingStrategy { get; set; }
    public bool? UseReranking { get; set; }
    public int? EfSearchOverride { get; set; }
    public string[]? AllowedFileTypes { get; set; }
    public string[]? TitleIncludes { get; set; }
    public DateTime? CreatedAfter { get; set; }
    public DateTime? CreatedBefore { get; set; }

    // Future: embedding provider override per bot
    public string? EmbeddingProvider { get; set; }
    public string? EmbeddingModel { get; set; }
    public string? EmbeddingBaseUrl { get; set; }
    public string? EmbeddingApiKey { get; set; }
}


