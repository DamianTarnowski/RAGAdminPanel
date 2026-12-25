using RAGAdminPanel.Fragments;
using RAGAdminPanel.Models;

namespace RAGAdminPanel.Services;

/// <summary>Materialize index rows only after the entire layout has been accepted.</summary>
public class TextChunkingService(ILogger<TextChunkingService> logger) : ITextChunkingService
{
    public Task<ChunkingResult> TryChunkTextAsync(
        string text, DocumentProcessingOptions options, CancellationToken cancellationToken = default)
    {
        int maximum = options.MaxChunkSize, minimum = options.MinChunkSize, overlap = options.ChunkOverlap;
        bool semantic = options.UseSmartChunking;
        return Task.Run<ChunkingResult>(() =>
        {
            var result = PassageSplitter.Split(text, maximum, minimum, overlap, semantic, cancellationToken);
            if (result is SplitRefusal refusal) return refusal;
            if (result is not PassageList layout) throw new InvalidOperationException("Brak wyniku podziału.");

            List<ChunkInfo> rows = new(layout.Items.Count);
            foreach (var part in layout.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var content = text[part.Range];
                rows.Add(Describe(content, part.Start, part.End, part.Boundary, new()
                {
                    ["chunkIndex"] = rows.Count,
                    ["chunkingMethod"] = semantic ? "semantic_boundaries" : "fixed_size",
                    ["boundaryType"] = part.Boundary.ToString(),
                    ["overlap"] = part.Overlap,
                    ["requestedOverlap"] = overlap
                }));
            }

            logger.LogInformation("Podzielono dokument na {Count} fragmentów.", rows.Count);
            return new PreparedChunks(rows);
        }, cancellationToken);
    }

    // Compatibility entry points. New ingestion code handles the typed refusal
    // and can display it before sending any text to an embedding provider.
    public async Task<List<ChunkInfo>> ChunkTextAsync(
        string text, DocumentProcessingOptions options, CancellationToken cancellationToken = default)
    {
        var result = await TryChunkTextAsync(text, options, cancellationToken);
        if (result is PreparedChunks success) return success.Chunks;
        if (result is SplitRefusal refusal) logger.LogWarning("Odrzucono podział ({Code}). {Reason}", refusal.Code, refusal.Message);
        return [];
    }

    public Task<List<ChunkInfo>> ChunkByFixedSizeAsync(
        string text, int chunkSize, int overlap, CancellationToken cancellationToken = default) =>
        ChunkTextAsync(text, new() { MaxChunkSize = chunkSize, ChunkOverlap = overlap, UseSmartChunking = false },
            cancellationToken);

    public Task<List<ChunkInfo>> ChunkBySemanticBoundariesAsync(
        string text, int maxChunkSize, int minChunkSize, int overlap, CancellationToken cancellationToken = default) =>
        ChunkTextAsync(text, new()
        {
            MaxChunkSize = maxChunkSize, MinChunkSize = minChunkSize, ChunkOverlap = overlap, UseSmartChunking = true
        }, cancellationToken);

    public Task<List<ChunkInfo>> OptimizeChunksForEmbeddingsAsync(
        List<ChunkInfo> chunks, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        List<ChunkInfo> described = new(chunks.Count);
        foreach (var part in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            described.Add(Describe(part.Content, part.StartPosition, part.EndPosition,
                part.BoundaryType, new(part.Metadata)));
        }
        return Task.FromResult(described);
    }

    private static ChunkInfo Describe(
        string content, int start, int end, ChunkBoundaryType boundary, Dictionary<string, object> metadata)
    {
        // Never collapse whitespace, concatenate paragraphs or discard a short
        // answer. These exact strings are used later to highlight the source.
        int count = 0;
        bool terminal = false, hasText = false;
        foreach (char c in content)
        {
            if (c is '。' or '！' or '？')
            {
                if (hasText) count++;
                hasText = terminal = false;
            }
            else if (c is '.' or '!' or '?' or '…')
            {
                terminal = hasText;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (terminal)
                {
                    count++;
                    hasText = terminal = false;
                }
            }
            else if (c is not ('”' or '’' or '"' or '»' or ')' or ']'))
            {
                hasText = true;
                terminal = false;
            }
        }
        if (terminal) count++;
        metadata["optimized"] = true;
        metadata["originalLength"] = content.Length;
        metadata["cleanedLength"] = content.Length;
        metadata["hasCompleteSentences"] = count > 0;
        metadata["sentenceCount"] = count;

        return new ChunkInfo
        {
            Content = content, StartPosition = start, EndPosition = end, Metadata = metadata,
            HasCompleteSentences = count > 0, SentenceCount = count, BoundaryType = boundary
        };
    }
}
