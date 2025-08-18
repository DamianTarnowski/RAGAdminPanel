using RAGAdminPanel.Models;
using System.Text.RegularExpressions;

namespace RAGAdminPanel.Services;

/// <summary>
/// Implementacja serwisu inteligentnego chunkowania tekstu
/// </summary>
public class TextChunkingService : ITextChunkingService
{
    private readonly ILogger<TextChunkingService> _logger;
    
    // Wzorce regex dla wykrywania granic zdań i akapitów
    private static readonly Regex SentencePattern = new(
        @"(?<=[.!?])\s+(?=[A-ZĄĆĘŁŃÓŚŹŻ])", 
        RegexOptions.Compiled | RegexOptions.Multiline);
    
    private static readonly Regex ParagraphPattern = new(
        @"\n\s*\n", 
        RegexOptions.Compiled | RegexOptions.Multiline);
    
    private static readonly Regex SectionPattern = new(
        @"\n\s*(?:#{1,6}\s+.+|[A-ZĄĆĘŁŃÓŚŹŻ][^\n]*:)\s*\n", 
        RegexOptions.Compiled | RegexOptions.Multiline);

    public TextChunkingService(ILogger<TextChunkingService> logger)
    {
        _logger = logger;
    }

    public async Task<List<ChunkInfo>> ChunkTextAsync(
        string text, 
        DocumentProcessingOptions options, 
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new List<ChunkInfo>();
        }

        _logger.LogDebug("Rozpoczynanie chunkowania tekstu o długości {Length} znaków", text.Length);

        List<ChunkInfo> chunks;

        if (options.UseSmartChunking)
        {
            chunks = await ChunkBySemanticBoundariesAsync(
                text, 
                options.MaxChunkSize, 
                options.MinChunkSize, 
                options.ChunkOverlap, 
                cancellationToken);
        }
        else
        {
            chunks = await ChunkByFixedSizeAsync(
                text, 
                options.MaxChunkSize, 
                options.ChunkOverlap, 
                cancellationToken);
        }

        // Optymalizuj chunki
        chunks = await OptimizeChunksForEmbeddingsAsync(chunks, cancellationToken);

        _logger.LogInformation("Podzielono tekst na {ChunkCount} chunków", chunks.Count);
        
        return chunks;
    }

    public async Task<List<ChunkInfo>> ChunkByFixedSizeAsync(
        string text, 
        int chunkSize, 
        int overlap, 
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var chunks = new List<ChunkInfo>();
            var position = 0;
            var chunkIndex = 0;

            while (position < text.Length)
            {
                var actualChunkSize = Math.Min(chunkSize, text.Length - position);
                var chunkContent = text.Substring(position, actualChunkSize);

                chunks.Add(new ChunkInfo
                {
                    Content = chunkContent,
                    StartPosition = position,
                    EndPosition = position + actualChunkSize,
                    BoundaryType = ChunkBoundaryType.Arbitrary,
                    Metadata = new Dictionary<string, object>
                    {
                        ["chunkIndex"] = chunkIndex,
                        ["chunkingMethod"] = "fixed_size",
                        ["overlap"] = overlap
                    }
                });

                position += chunkSize - overlap;
                chunkIndex++;

                if (position >= text.Length) break;
            }

            return chunks;
        }, cancellationToken);
    }

    public async Task<List<ChunkInfo>> ChunkBySemanticBoundariesAsync(
        string text, 
        int maxChunkSize, 
        int minChunkSize, 
        int overlap, 
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var chunks = new List<ChunkInfo>();
            
            // Najpierw podziel na akapity
            var paragraphs = SplitIntoParagraphs(text);
            
            var currentChunk = new List<string>();
            var currentLength = 0;
            var globalPosition = 0;
            var chunkIndex = 0;

            foreach (var paragraph in paragraphs)
            {
                // Jeśli akapit sam w sobie jest za duży, podziel go na zdania
                if (paragraph.Length > maxChunkSize)
                {
                    // Zapisz obecny chunk jeśli nie jest pusty
                    if (currentChunk.Any())
                    {
                        var chunkContent = string.Join("\n", currentChunk);
                        chunks.Add(CreateChunkInfo(chunkContent, globalPosition - chunkContent.Length, globalPosition, chunkIndex++, ChunkBoundaryType.Paragraph));
                        currentChunk.Clear();
                        currentLength = 0;
                    }

                    // Podziel duży akapit na zdania
                    var sentenceChunks = ChunkLargeParagraph(paragraph, maxChunkSize, minChunkSize, overlap);
                    foreach (var sentenceChunk in sentenceChunks)
                    {
                        chunks.Add(CreateChunkInfo(sentenceChunk, globalPosition, globalPosition + sentenceChunk.Length, chunkIndex++, ChunkBoundaryType.Sentence));
                        globalPosition += sentenceChunk.Length;
                    }
                }
                else
                {
                    // Sprawdź czy dodanie tego akapitu nie przekroczy limitu
                    if (currentLength + paragraph.Length > maxChunkSize && currentChunk.Any())
                    {
                        // Zapisz obecny chunk
                        var chunkContent = string.Join("\n", currentChunk);
                        chunks.Add(CreateChunkInfo(chunkContent, globalPosition - chunkContent.Length, globalPosition, chunkIndex++, ChunkBoundaryType.Paragraph));
                        
                        // Rozpocznij nowy chunk z overlap
                        if (overlap > 0 && currentChunk.Any())
                        {
                            var overlapContent = GetOverlapContent(currentChunk, overlap);
                            currentChunk = new List<string> { overlapContent };
                            currentLength = overlapContent.Length;
                        }
                        else
                        {
                            currentChunk.Clear();
                            currentLength = 0;
                        }
                    }

                    currentChunk.Add(paragraph);
                    currentLength += paragraph.Length;
                    globalPosition += paragraph.Length;
                }
            }

            // Dodaj ostatni chunk jeśli nie jest pusty
            if (currentChunk.Any())
            {
                var chunkContent = string.Join("\n", currentChunk);
                chunks.Add(CreateChunkInfo(chunkContent, globalPosition - chunkContent.Length, globalPosition, chunkIndex, ChunkBoundaryType.Paragraph));
            }

            return chunks;
        }, cancellationToken);
    }

    public async Task<List<ChunkInfo>> OptimizeChunksForEmbeddingsAsync(
        List<ChunkInfo> chunks, 
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var optimizedChunks = new List<ChunkInfo>();

            foreach (var chunk in chunks)
            {
                // Wyczyść chunk z nadmiarowych białych znaków
                var cleanedContent = CleanChunkContent(chunk.Content);
                
                if (string.IsNullOrWhiteSpace(cleanedContent) || cleanedContent.Length < 10)
                {
                    _logger.LogDebug("Pomijanie zbyt krótkiego chunka: {Length} znaków", cleanedContent.Length);
                    continue;
                }

                var optimizedChunk = new ChunkInfo
                {
                    Content = cleanedContent,
                    StartPosition = chunk.StartPosition,
                    EndPosition = chunk.EndPosition,
                    BoundaryType = chunk.BoundaryType,
                    HasCompleteSentences = HasCompleteSentences(cleanedContent),
                    SentenceCount = CountSentences(cleanedContent),
                    Metadata = new Dictionary<string, object>(chunk.Metadata)
                    {
                        ["optimized"] = true,
                        ["originalLength"] = chunk.Content.Length,
                        ["cleanedLength"] = cleanedContent.Length,
                        ["hasCompleteSentences"] = HasCompleteSentences(cleanedContent),
                        ["sentenceCount"] = CountSentences(cleanedContent)
                    }
                };

                optimizedChunks.Add(optimizedChunk);
            }

            _logger.LogInformation("Zoptymalizowano {OriginalCount} chunków do {OptimizedCount}", 
                chunks.Count, optimizedChunks.Count);

            return optimizedChunks;
        }, cancellationToken);
    }

    #region Private Methods

    private List<string> SplitIntoParagraphs(string text)
    {
        var paragraphs = ParagraphPattern.Split(text)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .ToList();

        return paragraphs;
    }

    private List<string> ChunkLargeParagraph(string paragraph, int maxChunkSize, int minChunkSize, int overlap)
    {
        var chunks = new List<string>();
        var sentences = SplitIntoSentences(paragraph);
        
        var currentChunk = new List<string>();
        var currentLength = 0;

        foreach (var sentence in sentences)
        {
            if (currentLength + sentence.Length > maxChunkSize && currentChunk.Any())
            {
                // Zapisz obecny chunk
                chunks.Add(string.Join(" ", currentChunk));
                
                // Rozpocznij nowy chunk z overlap
                if (overlap > 0 && currentChunk.Any())
                {
                    var overlapSentences = GetOverlapSentences(currentChunk, overlap);
                    currentChunk = overlapSentences.ToList();
                    currentLength = overlapSentences.Sum(s => s.Length);
                }
                else
                {
                    currentChunk.Clear();
                    currentLength = 0;
                }
            }

            currentChunk.Add(sentence);
            currentLength += sentence.Length;
        }

        // Dodaj ostatni chunk
        if (currentChunk.Any())
        {
            chunks.Add(string.Join(" ", currentChunk));
        }

        return chunks;
    }

    private List<string> SplitIntoSentences(string text)
    {
        var sentences = SentencePattern.Split(text)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

        return sentences;
    }

    private ChunkInfo CreateChunkInfo(string content, int start, int end, int index, ChunkBoundaryType boundaryType)
    {
        return new ChunkInfo
        {
            Content = content,
            StartPosition = start,
            EndPosition = end,
            BoundaryType = boundaryType,
            HasCompleteSentences = HasCompleteSentences(content),
            SentenceCount = CountSentences(content),
            Metadata = new Dictionary<string, object>
            {
                ["chunkIndex"] = index,
                ["chunkingMethod"] = "semantic_boundaries",
                ["boundaryType"] = boundaryType.ToString()
            }
        };
    }

    private string GetOverlapContent(List<string> chunks, int overlapSize)
    {
        var overlapContent = string.Join("\n", chunks.TakeLast(Math.Min(2, chunks.Count)));
        
        if (overlapContent.Length <= overlapSize)
            return overlapContent;
        
        // Przytnij do rozmiaru overlap, próbując zachować pełne słowa
        var words = overlapContent.Split(' ');
        var result = "";
        
        for (int i = words.Length - 1; i >= 0; i--)
        {
            var candidate = string.Join(" ", words.Skip(i));
            if (candidate.Length <= overlapSize)
            {
                result = candidate;
                break;
            }
        }

        return result;
    }

    private IEnumerable<string> GetOverlapSentences(List<string> sentences, int overlapSize)
    {
        var overlap = new List<string>();
        var totalLength = 0;

        for (int i = sentences.Count - 1; i >= 0; i--)
        {
            if (totalLength + sentences[i].Length <= overlapSize)
            {
                overlap.Insert(0, sentences[i]);
                totalLength += sentences[i].Length;
            }
            else
            {
                break;
            }
        }

        return overlap;
    }

    private static string CleanChunkContent(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return "";

        // Usuń nadmiarowe białe znaki
        content = Regex.Replace(content, @"\s+", " ");
        
        // Usuń nadmiarowe nowe linie
        content = Regex.Replace(content, @"\n\s*\n\s*\n", "\n\n");
        
        return content.Trim();
    }

    private static bool HasCompleteSentences(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        return trimmed.EndsWith('.') || trimmed.EndsWith('!') || trimmed.EndsWith('?');
    }

    private static int CountSentences(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;

        var sentenceEnders = new[] { '.', '!', '?' };
        return text.Count(c => sentenceEnders.Contains(c));
    }

    #endregion
}
