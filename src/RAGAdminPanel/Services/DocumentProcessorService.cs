using RAGAdminPanel.Models;
using Microsoft.AspNetCore.Components.Forms;
using System.Diagnostics;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using HtmlAgilityPack;
using System.Text.RegularExpressions;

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
                    ["linesCount"] = extractedText.Split('\n').Length
                }
            };

            // Podziel na chunki
            var chunks = await _chunkingService.ChunkTextAsync(extractedText, options, cancellationToken);
            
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
        var stopwatch = Stopwatch.StartNew();
        options ??= new DocumentProcessingOptions();
        
        try
        {
            if (!File.Exists(filePath))
            {
                return DocumentProcessingResult.Failed($"Plik nie istnieje: {filePath}");
            }

            var fileInfo = new FileInfo(filePath);
            var fileName = fileInfo.Name;
            
            if (!IsFileSupported(fileName))
            {
                return DocumentProcessingResult.Failed($"Nieobsługiwany typ pliku: {Path.GetExtension(fileName)}");
            }

            // Wczytaj i przetworz plik
            var extractedText = await ExtractTextFromFileAsync(filePath, cancellationToken);
            
            return await ProcessTextAsync(extractedText, Path.GetFileNameWithoutExtension(fileName), options, cancellationToken);
        }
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
                    ["linesCount"] = text.Split('\n').Length,
                    ["source"] = "direct_text"
                }
            };

            // Podziel na chunki
            var chunks = await _chunkingService.ChunkTextAsync(text, options, cancellationToken);
            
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
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas przetwarzania tekstu");
            return DocumentProcessingResult.Failed($"Błąd przetwarzania tekstu: {ex.Message}");
        }
    }

    public async Task<string> ExtractTextAsync(IBrowserFile file, CancellationToken cancellationToken = default)
    {
        using var stream = file.OpenReadStream(maxAllowedSize: 50 * 1024 * 1024);
        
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
        // Wyczyść istniejące chunki
        document.Chunks.Clear();
        document.UpdatedAt = DateTime.UtcNow;
        
        // Przetwórz ponownie
        return await ProcessTextAsync(document.Content, document.Title, options, cancellationToken);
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
        return await Task.Run(() =>
        {
            try
            {
                using var document = PdfDocument.Open(stream);
                var textBuilder = new StringBuilder();
                
                foreach (var page in document.GetPages())
                {
                    var text = ContentOrderTextExtractor.GetText(page);
                    textBuilder.AppendLine(text);
                }
                
                return CleanExtractedText(textBuilder.ToString());
            }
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

                // Ekstraktuj tekst z wszystkich paragrafów
                foreach (var paragraph in body.Elements<Paragraph>())
                {
                    var paragraphText = paragraph.InnerText;
                    if (!string.IsNullOrWhiteSpace(paragraphText))
                    {
                        textBuilder.AppendLine(paragraphText);
                    }
                }

                // Ekstraktuj tekst z tabel
                foreach (var table in body.Elements<Table>())
                {
                    foreach (var row in table.Elements<TableRow>())
                    {
                        var rowTexts = row.Elements<TableCell>().Select(cell => cell.InnerText);
                        textBuilder.AppendLine(string.Join(" | ", rowTexts));
                    }
                }

                return CleanExtractedText(textBuilder.ToString());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd podczas ekstraktowania tekstu z DOCX");
                throw new InvalidOperationException("Nie udało się przetworzyć pliku DOCX", ex);
            }
        }, cancellationToken);
    }

    private async Task<string> ExtractFromTextAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = await reader.ReadToEndAsync(cancellationToken);
        return CleanExtractedText(text);
    }

    private async Task<string> ExtractFromHtmlAsync(Stream stream, CancellationToken cancellationToken)
    {
        return await Task.Run(async () =>
        {
            try
            {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var html = await reader.ReadToEndAsync(cancellationToken);
                
                var doc = new HtmlDocument();
                doc.LoadHtml(html);
                
                // Usuń skrypty i style
                doc.DocumentNode.Descendants()
                    .Where(n => n.Name == "script" || n.Name == "style")
                    .ToList()
                    .ForEach(n => n.Remove());
                
                var text = doc.DocumentNode.InnerText;
                return CleanExtractedText(text);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd podczas ekstraktowania tekstu z HTML");
                throw new InvalidOperationException("Nie udało się przetworzyć pliku HTML", ex);
            }
        }, cancellationToken);
    }

    private static string CleanExtractedText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        
        // Usuń nadmiarowe białe znaki
        text = Regex.Replace(text, @"\s+", " ");
        
        // Usuń nadmiarowe nowe linie
        text = Regex.Replace(text, @"\n\s*\n", "\n\n");
        
        // Trim i normalizuj
        text = text.Trim();
        
        return text;
    }

    private async Task GenerateEmbeddingsForDocument(Models.Document document, CancellationToken cancellationToken)
    {
        // Wybór providera: 1) override w metadanych dokumentu; 2) preferencja tenant z UiSettings; 3) domyślny z DI
        IEmbeddingService provider = _embeddingService;
        if (document.Metadata.TryGetValue("embeddingProviderOverride", out var provObj) && provObj is string provOv && !string.IsNullOrWhiteSpace(provOv))
        {
            provider = _embeddingResolver.Get(provOv);
        }
        else
        {
            var prefs = await _settingsService.GetEmbeddingPreferencesAsync();
            provider = _embeddingResolver.Get(prefs.Provider);
        }
        var providerInfo = provider.GetProviderInfo();
        
        _logger.LogInformation("Generowanie embeddingów dla {ChunkCount} chunków używając {Model}", 
            document.Chunks.Count, providerInfo.ModelName);
        
        var chunkContents = document.Chunks.Select(c => c.Content).ToList();
        var embeddings = await provider.GenerateEmbeddingsAsync(chunkContents, cancellationToken);
        
        for (int i = 0; i < document.Chunks.Count && i < embeddings.Count; i++)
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
