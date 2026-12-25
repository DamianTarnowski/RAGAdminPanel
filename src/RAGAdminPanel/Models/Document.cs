namespace RAGAdminPanel.Models;

/// <summary>
/// Model dokumentu w systemie RAG
/// </summary>
public class Document
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string? SourcePath { get; set; }
    public string FileType { get; set; } = "";
    public long FileSizeBytes { get; set; }
    public Dictionary<string, object> Metadata { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    
    /// <summary>
    /// Lista chunków tekstu z tego dokumentu
    /// </summary>
    public List<TextChunk> Chunks { get; set; } = new();
}

/// <summary>
/// Chunk tekstu z dokumentu
/// </summary>
public class TextChunk
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DocumentId { get; set; }
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = "";
    public int StartPosition { get; set; }
    public int EndPosition { get; set; }
    public Dictionary<string, object> Metadata { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    
    /// <summary>
    /// Embedding wektora dla tego chunka
    /// </summary>
    public float[]? Embedding { get; set; }
    public string? EmbeddingModel { get; set; }
}

/// <summary>
/// Model dla chunka w semantic search z dodatkową informacją o relevancji
/// </summary>
public class SemanticSearchChunk
{
    public Guid Id { get; set; }
    public Guid DocumentId { get; set; }
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = string.Empty;
    public double Similarity { get; set; }
    public string EmbeddingModel { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    
    /// <summary>
    /// Wynik relevancji z LLM reranker (jeśli używany)
    /// </summary>
    public double? LLMRelevanceScore { get; set; }
    
    /// <summary>
    /// Uzasadnienie z LLM reranker (jeśli dostępne)
    /// </summary>
    public string? LLMReasoning { get; set; }
    
    /// <summary>
    /// Rozszerzony kontekst (z sąsiadujących chunków)
    /// </summary>
    public string? ExtendedContext { get; set; }
    
    /// <summary>
    /// Metadane związane z wyszukiwaniem
    /// </summary>
    public Dictionary<string, object> SearchMetadata { get; set; } = new();
}

/// <summary>
/// Wynik przetwarzania dokumentu
/// </summary>
public class DocumentProcessingResult
{
    public bool Success { get; set; }
    public Document? Document { get; set; }
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public TimeSpan ProcessingTime { get; set; }
    public int ExtractedChunks { get; set; }
    
    public static DocumentProcessingResult Failed(string error)
    {
        return new DocumentProcessingResult
        {
            Success = false,
            Errors = { error }
        };
    }
    
    public static DocumentProcessingResult Successful(Document document, TimeSpan processingTime)
    {
        return new DocumentProcessingResult
        {
            Success = true,
            Document = document,
            ProcessingTime = processingTime,
            ExtractedChunks = document.Chunks.Count
        };
    }
}

/// <summary>
/// Opcje przetwarzania dokumentu
/// </summary>
public record DocumentProcessingOptions
{
    /// <summary>
    /// Maksymalny rozmiar chunka w znakach
    /// </summary>
    public int MaxChunkSize { get; set; } = 1000;
    
    /// <summary>
    /// Nakładanie między chunkami w znakach
    /// </summary>
    public int ChunkOverlap { get; set; } = 200;
    
    /// <summary>
    /// Czy używać inteligentnego chunkowania (po zdaniach/akapitach)
    /// </summary>
    public bool UseSmartChunking { get; set; } = true;
    
    /// <summary>
    /// Czy automatycznie generować embeddingi
    /// </summary>
    public bool GenerateEmbeddings { get; set; } = true;
    
    /// <summary>
    /// Czy zachować oryginalną strukturę dokumentu w metadanych
    /// </summary>
    public bool PreserveStructure { get; set; } = true;
    
    /// <summary>
    /// Preferowana minimalna długość fragmentu przy szukaniu granic. Krótkie zakończenie pozostaje w źródle.
    /// </summary>
    public int MinChunkSize { get; set; } = 50;

    /// <summary>
    /// Wymuś konkretny provider embeddingów dla tego przetwarzania ("Local" | "OpenAI" | "GoogleGemini" | "AzureOpenAI")
    /// Jeśli null, użyty zostanie provider domyślny z konfiguracji aplikacji.
    /// </summary>
    public string? EmbeddingProviderOverride { get; set; }
}

/// <summary>
/// Rodzaje obsługiwanych plików
/// </summary>
public enum SupportedFileType
{
    PDF,
    DOCX,
    TXT,
    MD,
    HTML,
    Unknown
}

/// <summary>
/// Rozszerzenia pomocnicze dla DocumentProcessing
/// </summary>
public static class DocumentExtensions
{
    public static SupportedFileType GetFileType(string filename)
    {
        var extension = Path.GetExtension(filename).ToLowerInvariant();
        return extension switch
        {
            ".pdf" => SupportedFileType.PDF,
            ".docx" => SupportedFileType.DOCX,
            ".txt" => SupportedFileType.TXT,
            ".md" => SupportedFileType.MD,
            ".html" or ".htm" => SupportedFileType.HTML,
            _ => SupportedFileType.Unknown
        };
    }
    
    public static bool IsSupported(string filename)
    {
        return GetFileType(filename) != SupportedFileType.Unknown;
    }
    
    public static string FormatFileSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB" };
        int order = 0;
        double size = bytes;
        
        while (size >= 1024 && order < sizes.Length - 1)
        {
            order++;
            size /= 1024;
        }
        
        return $"{size:0.##} {sizes[order]}";
    }
}
