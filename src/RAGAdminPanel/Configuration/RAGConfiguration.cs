namespace RAGAdminPanel.Configuration;

/// <summary>
/// Konfiguracja systemu RAG
/// </summary>
public class RAGConfiguration
{
    public const string SectionName = "RAG";

    /// <summary>
    /// Provider embeddingów: Local, OpenAI, AzureOpenAI, GoogleGemini, Ollama
    /// </summary>
    public string EmbeddingProvider { get; set; } = "OpenAI";

    /// <summary>
    /// Provider rerankingu: Semantic, LLM, Cohere
    /// </summary>
    public string RerankingProvider { get; set; } = "Semantic";

    /// <summary>
    /// Konfiguracja OpenAI
    /// </summary>
    public OpenAIConfig OpenAI { get; set; } = new();

    /// <summary>
    /// Konfiguracja Azure OpenAI
    /// </summary>
    public AzureOpenAIConfig AzureOpenAI { get; set; } = new();

    /// <summary>
    /// Konfiguracja Google Gemini
    /// </summary>
    public GoogleGeminiConfig GoogleGemini { get; set; } = new();

    /// <summary>
    /// Konfiguracja Ollama (OpenAI-compatible API)
    /// </summary>
    public OllamaConfig Ollama { get; set; } = new();

    /// <summary>
    /// Konfiguracja Anthropic Claude
    /// </summary>
    public AnthropicConfig Anthropic { get; set; } = new();

    /// <summary>
    /// Konfiguracja xAI Grok
    /// </summary>
    public xAIConfig xAI { get; set; } = new();

    /// <summary>
    /// Konfiguracja Cohere
    /// </summary>
    public CohereConfig Cohere { get; set; } = new();

    /// <summary>
    /// Konfiguracja OpenRouter (OpenAI-compatible multi‑provider endpoint)
    /// </summary>
    public OpenRouterConfig OpenRouter { get; set; } = new();

    /// <summary>
    /// Konfigurowalny OpenAI‑compatible endpoint (np. DeepSeek, Together, lokalne proxy)
    /// </summary>
    public CustomOpenAIConfig CustomOpenAI { get; set; } = new();

    /// <summary>
    /// Konfiguracja PostgreSQL
    /// </summary>
    public PostgreSQLConfig PostgreSQL { get; set; } = new();

    /// <summary>
    /// Konfiguracja bazy grafowej
    /// </summary>
    public GraphDatabaseConfig GraphDatabase { get; set; } = new();

    /// <summary>
    /// Ustawienia chunkowania dokumentów
    /// </summary>
    public ChunkingConfig Chunking { get; set; } = new();

    /// <summary>
    /// Ustawienia diagnostyki i logowania
    /// </summary>
    public DiagnosticsConfig Diagnostics { get; set; } = new();
}

public class OpenAIConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string ChatModel { get; set; } = "gpt-4o";
    public string EmbeddingModel { get; set; } = "text-embedding-3-large";
    /// <summary>
    /// Docelowy wymiar embeddingu (Matryoshka). Dla 3-large: 1536 rekomendowane pod pgvector(1536).
    /// </summary>
    public int EmbeddingDimensions { get; set; } = 1536;
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";
}

public class AzureOpenAIConfig
{
    public string Endpoint { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string ChatModel { get; set; } = "gpt-4";
    public string EmbeddingModel { get; set; } = "text-embedding-ada-002";
}

public class GoogleGeminiConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string ChatModel { get; set; } = "gemini-2.5-pro";
    public string EmbeddingModel { get; set; } = "gemini-embedding-001";
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
}

public class AnthropicConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string ChatModel { get; set; } = "claude-3.7-sonnet";
    public string BaseUrl { get; set; } = "https://api.anthropic.com";
}

public class xAIConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string ChatModel { get; set; } = "grok-4";
    public string BaseUrl { get; set; } = "https://api.x.ai/v1";
}

public class CohereConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string ChatModel { get; set; } = "command-r-plus";
    public string EmbeddingModel { get; set; } = "embed-v3";
    public string RerankModel { get; set; } = "rerank-v3.5";
    public string BaseUrl { get; set; } = "https://api.cohere.com";
}

public class OllamaConfig
{
    public string BaseUrl { get; set; } = "http://localhost:11434/v1";
    public string ChatModel { get; set; } = "llama3.1";
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
}

public class OpenRouterConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string ChatModel { get; set; } = "openai/gpt-4o";
    public string BaseUrl { get; set; } = "https://openrouter.ai/api/v1";
}

public class CustomOpenAIConfig
{
    public string ApiKey { get; set; } = string.Empty;
    public string ChatModel { get; set; } = "gpt-4o";
    public string EmbeddingModel { get; set; } = "text-embedding-3-small";
    public string BaseUrl { get; set; } = "https://api.example.com/v1";
}

public class PostgreSQLConfig
{
    public string ConnectionString { get; set; } = "Host=localhost;Database=ragdb;Username=postgres;Password=postgres";
    public string VectorTableName { get; set; } = "document_embeddings";

    // HNSW tuning and indexing options
    public bool UseHalfPrecisionIndex { get; set; } = false;
    public int HnswM { get; set; } = 16;
    public int HnswEfConstruction { get; set; } = 64;
    public int HnswEfSearch { get; set; } = 100;
}

public class GraphDatabaseConfig
{
    public string Provider { get; set; } = "Neo4j"; // Neo4j, Memgraph, None
    public string ConnectionString { get; set; } = "bolt://localhost:7687";
    public string Username { get; set; } = "neo4j";
    public string Password { get; set; } = "password";
}

public class ChunkingConfig
{
    public int MaxChunkSize { get; set; } = 1000;
    public int ChunkOverlap { get; set; } = 200;
    public bool UseSmartChunking { get; set; } = true;
}

public class DiagnosticsConfig
{
    /// <summary>
    /// Włącza szczegółowe logowanie operacji RAG (request/response, timings, errors)
    /// </summary>
    public bool EnableVerboseLogging { get; set; } = false;
    
    /// <summary>
    /// Loguje szczegóły wywołań API (headers, payloads) - UWAGA: może zawierać klucze API
    /// </summary>
    public bool LogApiCalls { get; set; } = false;
    
    /// <summary>
    /// Włącza metryki wydajności dla każdego kroku pipeline RAG
    /// </summary>
    public bool EnablePerformanceMetrics { get; set; } = true;
    
    /// <summary>
    /// Maksymalny rozmiar contentu do logowania (znaki)
    /// </summary>
    public int MaxContentLengthToLog { get; set; } = 1000;
}