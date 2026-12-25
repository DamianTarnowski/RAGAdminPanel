using RAGAdminPanel.Fragments;
using RAGAdminPanel.Models;
using Microsoft.AspNetCore.Components.Forms;
using System.Diagnostics;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using HtmlAgilityPack;

namespace RAGAdminPanel.Services;

/// <summary>
/// Implementacja serwisu przetwarzania dokumentów
/// </summary>
public class DocumentProcessorService : IDocumentProcessorService
{
    private readonly ITextChunkingService _chunkingService;
    private readonly IEmbeddingService _embeddingService;
    private readonly IEmbeddingServiceResolver _embeddingResolver;
    private readonly ISettingsService _settingsService;
    private readonly ILogger<DocumentProcessorService> _logger;
    
    private static readonly HashSet<string> SupportedExtensions = new()
    {
        ".pdf", ".docx", ".txt", ".md", ".html", ".htm"
    };

    public DocumentProcessorService(
        ITextChunkingService chunkingService,
        IEmbeddingService embeddingService,
        ILogger<DocumentProcessorService> logger,
        IEmbeddingServiceResolver embeddingResolver,
        ISettingsService settingsService)
    {
        _chunkingService = chunkingService;
        _embeddingService = embeddingService;
        _logger = logger;
        _embeddingResolver = embeddingResolver;
        _settingsService = settingsService;
    }

    public async Task<DocumentProcessingResult> ProcessDocumentAsync(
        IBrowserFile file, 
        DocumentProcessingOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        options ??= new DocumentProcessingOptions();
        
        try
        {
            _logger.LogInformation("Rozpoczynanie przetwarzania pliku: {FileName} ({FileSize} bytes)", 
                file.Name, file.Size);

            // Walidacja pliku
            if (!IsFileSupported(file.Name))
            {
                return DocumentProcessingResult.Failed($"Nieobsługiwany typ pliku: {Path.GetExtension(file.Name)}");
            }

            if (file.Size > 50 * 1024 * 1024) // 50MB limit
            {
                return DocumentProcessingResult.Failed("Plik jest za duży (maksymalnie 50MB)");
            }

            // Ekstraktuj tekst z pliku
            var extractedText = await ExtractTextAsync(file, cancellationToken);
            
            if (string.IsNullOrWhiteSpace(extractedText))
            {
                return DocumentProcessingResult.Failed("Nie udało się wyekstraktować tekstu z pliku");
            }

            // Stwórz dokument
            var document = new Models.Document
            {
                Title = Path.GetFileNameWithoutExtension(file.Name),
                Content = extractedText,
                SourcePath = file.Name,
                FileType = DocumentExtensions.GetFileType(file.Name).ToString(),
                FileSizeBytes = file.Size,
                Metadata = new Dictionary<string, object>
                {
                    ["originalFileName"] = file.Name,
                    ["contentType"] = file.ContentType,
                    ["extractedAt"] = DateTime.UtcNow,
                    ["charactersCount"] = extractedText.Length,
                    ["linesCount"] = extractedText.AsSpan().Count('\n') + 1
                }
            };

            // Podziel na chunki
            var split = await _chunkingService.TryChunkTextAsync(extractedText, options, cancellationToken);
            if (split is SplitRefusal rejected) return DocumentProcessingResult.Failed(rejected.Message);
            if (split is not PreparedChunks ready) return DocumentProcessingResult.Failed("Nie udało się podzielić tekstu.");
            var chunks = ready.Chunks;
            
            // Przypisz chunki do dokumentu
            for (int i = 0; i < chunks.Count; i++)
            {
                document.Chunks.Add(new TextChunk
                {
                    DocumentId = document.Id,
                    ChunkIndex = i,
                    Content = chunks[i].Content,
                    StartPosition = chunks[i].StartPosition,
                    EndPosition = chunks[i].EndPosition,
                    Metadata = chunks[i].Metadata
                });
            }

            // Jeśli ustawiono override providera w opcjach przetwarzania – zapisz do metadanych zanim wygenerujemy embeddingi
            if (!string.IsNullOrWhiteSpace(options.EmbeddingProviderOverride))
            {
                document.Metadata["embeddingProviderOverride"] = options.EmbeddingProviderOverride!;
            }

            // Generuj embeddingi jeśli włączone
            if (options.GenerateEmbeddings)
            {
                await GenerateEmbeddingsForDocument(document, cancellationToken);
            }

            stopwatch.Stop();
            
            _logger.LogInformation(
                "Pomyślnie przetworzono dokument {FileName}: {ChunkCount} chunków, {ProcessingTime}ms",
                file.Name, document.Chunks.Count, stopwatch.ElapsedMilliseconds);

            return DocumentProcessingResult.Successful(document, stopwatch.Elapsed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas przetwarzania pliku {FileName}", file.Name);
            return DocumentProcessingResult.Failed($"Błąd przetwarzania: {ex.Message}");
        }
    }

    public async Task<DocumentProcessingResult> ProcessDocumentAsync(
        string filePath,
        DocumentProcessingOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new DocumentProcessingOptions();

        try
        {
            if (!File.Exists(filePath))
            {
                return DocumentProcessingResult.Failed($"Plik nie istnieje: {filePath}");
            }

            var fileInfo = new FileInfo(filePath);
            if (fileInfo.Length > 50 * 1024 * 1024) return DocumentProcessingResult.Failed("Plik przekracza 50 MiB.");
            var fileName = fileInfo.Name;
            
            if (!IsFileSupported(fileName))
            {
                return DocumentProcessingResult.Failed($"Nieobsługiwany typ pliku: {Path.GetExtension(fileName)}");
            }

            // Wczytaj i przetworz plik
            var extractedText = await ExtractTextFromFileAsync(filePath, cancellationToken);
            
            var result = await ProcessTextAsync(extractedText, Path.GetFileNameWithoutExtension(fileName), options, cancellationToken);
            if (result.Document is { } document)
            {
                document.SourcePath = fileName;
                document.FileType = DocumentExtensions.GetFileType(fileName).ToString();
                document.FileSizeBytes = fileInfo.Length;
                document.Metadata["source"] = "file";
                document.Metadata["originalFileName"] = fileName;
            }
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas przetwarzania pliku {FilePath}", filePath);
            return DocumentProcessingResult.Failed($"Błąd przetwarzania: {ex.Message}");
        }
    }

    public async Task<DocumentProcessingResult> ProcessTextAsync(
        string text,
        string title,
        DocumentProcessingOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        options ??= new DocumentProcessingOptions();
        
        try
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return DocumentProcessingResult.Failed("Tekst jest pusty");
            }

            var document = new Models.Document
            {
                Title = title,
                Content = text,
                FileType = "TEXT",
                FileSizeBytes = Encoding.UTF8.GetByteCount(text),
                Metadata = new Dictionary<string, object>
                {
                    ["processedAt"] = DateTime.UtcNow,
                    ["charactersCount"] = text.Length,
                    ["linesCount"] = text.AsSpan().Count('\n') + 1,
                    ["source"] = "direct_text"
                }
            };

            // Podziel na chunki
            var split = await _chunkingService.TryChunkTextAsync(text, options, cancellationToken);
            if (split is SplitRefusal rejected) return DocumentProcessingResult.Failed(rejected.Message);
            if (split is not PreparedChunks ready) return DocumentProcessingResult.Failed("Nie udało się podzielić tekstu.");
            var chunks = ready.Chunks;
            
            // Przypisz chunki do dokumentu
            for (int i = 0; i < chunks.Count; i++)
            {
                document.Chunks.Add(new TextChunk
                {
                    DocumentId = document.Id,
                    ChunkIndex = i,
                    Content = chunks[i].Content,
                    StartPosition = chunks[i].StartPosition,
                    EndPosition = chunks[i].EndPosition,
                    Metadata = chunks[i].Metadata
                });
            }

            // Jeśli ustawiono override providera w opcjach przetwarzania – zapisz do metadanych zanim wygenerujemy embeddingi
            if (!string.IsNullOrWhiteSpace(options.EmbeddingProviderOverride))
            {
                document.Metadata["embeddingProviderOverride"] = options.EmbeddingProviderOverride!;
            }

            // Generuj embeddingi jeśli włączone
            if (options.GenerateEmbeddings)
            {
                await GenerateEmbeddingsForDocument(document, cancellationToken);
            }

            stopwatch.Stop();
            return DocumentProcessingResult.Successful(document, stopwatch.Elapsed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas przetwarzania tekstu");
            return DocumentProcessingResult.Failed($"Błąd przetwarzania tekstu: {ex.Message}");
        }
    }

    public async Task<string> ExtractTextAsync(IBrowserFile file, CancellationToken cancellationToken = default)
    {
        await using var stream = file.OpenReadStream(maxAllowedSize: 50 * 1024 * 1024, cancellationToken: cancellationToken);
        
        var fileType = DocumentExtensions.GetFileType(file.Name);
        
        return fileType switch
        {
            SupportedFileType.PDF => await ExtractFromPdfAsync(stream, cancellationToken),
            SupportedFileType.DOCX => await ExtractFromDocxAsync(stream, cancellationToken),
            SupportedFileType.TXT or SupportedFileType.MD => await ExtractFromTextAsync(stream, cancellationToken),
            SupportedFileType.HTML => await ExtractFromHtmlAsync(stream, cancellationToken),
            _ => throw new NotSupportedException($"Nieobsługiwany typ pliku: {fileType}")
        };
    }

    public bool IsFileSupported(string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return SupportedExtensions.Contains(extension);
    }

    public IReadOnlyList<string> GetSupportedExtensions()
    {
        return SupportedExtensions.ToList().AsReadOnly();
    }

    public async Task<DocumentProcessingResult> ReprocessDocumentAsync(
        Models.Document document,
        DocumentProcessingOptions options,
        CancellationToken cancellationToken = default)
    {
        // Build a replacement independently. A refusal or cancellation leaves
        // the original, its stable identity and its current index untouched.
        var request = options;
        if (string.IsNullOrWhiteSpace(request.EmbeddingProviderOverride) &&
            document.Metadata.TryGetValue("embeddingProviderOverride", out var provider) &&
            !string.IsNullOrWhiteSpace(provider?.ToString()))
            request = request with { EmbeddingProviderOverride = provider.ToString() };

        var result = await ProcessTextAsync(document.Content, document.Title, request, cancellationToken);
        if (result.Document is not { } replacement) return result;
        replacement.Id = document.Id;
        replacement.FileType = document.FileType;
        replacement.SourcePath = document.SourcePath;
        replacement.FileSizeBytes = document.FileSizeBytes;
        replacement.CreatedAt = document.CreatedAt;
        var processedAt = replacement.UpdatedAt;
        replacement.UpdatedAt = document.UpdatedAt;
        replacement.Metadata = new(document.Metadata)
        {
            ["processedAt"] = processedAt,
            ["charactersCount"] = replacement.Content.Length,
            ["linesCount"] = replacement.Content.AsSpan().Count('\n') + 1
        };
        if (!string.IsNullOrWhiteSpace(request.EmbeddingProviderOverride))
            replacement.Metadata["embeddingProviderOverride"] = request.EmbeddingProviderOverride;
        foreach (var part in replacement.Chunks) part.DocumentId = document.Id;
        return result;
    }

    #region Private Methods

    private async Task<string> ExtractTextFromFileAsync(string filePath, CancellationToken cancellationToken)
    {
        using var stream = File.OpenRead(filePath);
        var fileType = DocumentExtensions.GetFileType(filePath);
        
        return fileType switch
        {
            SupportedFileType.PDF => await ExtractFromPdfAsync(stream, cancellationToken),
            SupportedFileType.DOCX => await ExtractFromDocxAsync(stream, cancellationToken),
            SupportedFileType.TXT or SupportedFileType.MD => await ExtractFromTextAsync(stream, cancellationToken),
            SupportedFileType.HTML => await ExtractFromHtmlAsync(stream, cancellationToken),
            _ => throw new NotSupportedException($"Nieobsługiwany typ pliku: {fileType}")
        };
    }

    private async Task<string> ExtractFromPdfAsync(Stream stream, CancellationToken cancellationToken)
    {
        // Browser-backed streams support asynchronous reads only.
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;
        return await Task.Run(() =>
        {
            try
            {
                using var document = PdfDocument.Open(buffer);
                var textBuilder = new StringBuilder();
                
                foreach (var page in document.GetPages())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var text = ContentOrderTextExtractor.GetText(page);
                    textBuilder.AppendLine(text);
                }
                
                return textBuilder.ToString().TrimEnd('\r', '\n');
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd podczas ekstraktowania tekstu z PDF");
                throw new InvalidOperationException("Nie udało się przetworzyć pliku PDF", ex);
            }
        }, cancellationToken);
    }

    private async Task<string> ExtractFromDocxAsync(Stream stream, CancellationToken cancellationToken)
    {
        // OpenXML używa synchronicznych odczytów – skopiuj wejściowy stream do MemoryStream
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;

        return await Task.Run(() =>
        {
            try
            {
                using var doc = WordprocessingDocument.Open(buffer, false);
                var body = doc.MainDocumentPart?.Document?.Body;

                if (body == null)
                    return string.Empty;

                var textBuilder = new StringBuilder();

                foreach (var block in body.ChildElements)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (block is Paragraph paragraph)
                        textBuilder.AppendLine(paragraph.InnerText);
                    else if (block is Table table)
                    {
                        foreach (var row in table.Elements<TableRow>())
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            textBuilder.AppendLine(string.Join(" | ", row.Elements<TableCell>().Select(cell => cell.InnerText)));
                        }
                    }
                }

                return textBuilder.ToString().TrimEnd('\r', '\n');
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd podczas ekstraktowania tekstu z DOCX");
                throw new InvalidOperationException("Nie udało się przetworzyć pliku DOCX", ex);
            }
        }, cancellationToken);
    }

    private static async Task<string> ExtractFromTextAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private static async Task<string> ExtractFromHtmlAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var html = await reader.ReadToEndAsync(cancellationToken);
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var result = new StringBuilder();
        Stack<(HtmlNode Node, bool Closing)> stack = new();
        stack.Push((doc.DocumentNode, false));

        // Neither the parser's InnerText nor simple whitespace compression
        // preserves a separator between adjacent paragraphs or table cells.
        while (stack.TryPop(out var entry))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = entry.Node;
            if (node.Name is "script" or "head" or "style" or "template" || node.NodeType == HtmlNodeType.Comment)
                continue;
            if (node is HtmlTextNode text)
            {
                result.Append(HtmlEntity.DeEntitize(text.Text));
                continue;
            }
            if (node.Name is "p" or "div" or "section" or "article" or "header" or "footer"
                or "li" or "br" or "tr" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            {
                if (result.Length > 0 && result[^1] != '\n') result.Append('\n');
            }
            else if (node.Name is "td" or "th" && !entry.Closing && result.Length > 0 && result[^1] != '\n')
            {
                result.Append('\t');
            }
            if (entry.Closing) continue;
            stack.Push((node, true));
            for (var child = node.LastChild; child is not null; child = child.PreviousSibling)
                stack.Push((child, false));
        }
        return result.ToString().Trim();
    }

    private async Task GenerateEmbeddingsForDocument(Models.Document document, CancellationToken cancellationToken)
    {
        // Wybór providera: 1) override w metadanych dokumentu; 2) preferencja tenant z UiSettings; 3) domyślny z DI
        IEmbeddingService provider = _embeddingService;
        if (document.Metadata.TryGetValue("embeddingProviderOverride", out var provObj) && provObj is string provOv && !string.IsNullOrWhiteSpace(provOv))
        {
            provider = await _embeddingResolver.GetAsync(provOv, cancellationToken);
        }
        else
        {
            var prefs = await _settingsService.GetEmbeddingPreferencesAsync(cancellationToken: cancellationToken);
            provider = await _embeddingResolver.GetAsync(prefs.Provider, cancellationToken);
        }
        var providerInfo = provider.GetProviderInfo();
        
        _logger.LogInformation("Generowanie embeddingów dla {ChunkCount} chunków używając {Model}", 
            document.Chunks.Count, providerInfo.ModelName);
        
        var chunkContents = document.Chunks.Select(c => c.Content).ToList();
        var embeddings = await provider.GenerateEmbeddingsAsync(chunkContents, cancellationToken);
        
        if (embeddings.Count != document.Chunks.Count || embeddings.Any(vector => vector.IsEmpty))
            throw new InvalidDataException("Dostawca zwrócił niekompletny zestaw wektorów.");

        for (int i = 0; i < document.Chunks.Count; i++)
        {
            var vec = embeddings[i].Span.ToArray();
            // Jeśli provider zwróci >1536 (np. 3072), przytnij do 1536 (Matryoshka)
            if (vec.Length > 1536)
            {
                Array.Resize(ref vec, 1536);
            }
            document.Chunks[i].Embedding = vec;
            document.Chunks[i].EmbeddingModel = providerInfo.ModelName + ($"/{vec.Length}");
        }
        
        _logger.LogInformation("Wygenerowano embeddingi dla {Count} chunków", embeddings.Count);
    }

    #endregion
}
