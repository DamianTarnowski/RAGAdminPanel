using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Extensions.DependencyInjection;
using RAGAdminPanel.Fragments;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;
using Word = DocumentFormat.OpenXml.Wordprocessing;

namespace RAGAdminPanel.Tests;

public sealed class FilePassageTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("passage-extraction-");
    private static DocumentProcessingOptions Plan => new()
    {
        GenerateEmbeddings = false, MaxChunkSize = 25, MinChunkSize = 8, ChunkOverlap = 5
    };

    private async Task<Document> ImportAsync(string name, byte[] input)
    {
        await using var environment = IndexEnvironment.Create();
        await using var scope = environment.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<IDocumentProcessorService>();
        var path = Path.Combine(_root.FullName, name);
        await File.WriteAllBytesAsync(path, input);
        var processed = await processor.ProcessDocumentAsync(path, Plan);
        Assert.True(processed.Success, string.Join(" ", processed.Errors));
        var doc = Assert.IsType<Document>(processed.Document);
        Assert.Equal(name, doc.SourcePath);
        Assert.Equal(input.Length, doc.FileSizeBytes);
        Assert.NotEmpty(doc.Chunks);
        Assert.All(doc.Chunks, part =>
        {
            Assert.Null(part.Embedding);
            Assert.Equal(doc.Content[part.StartPosition..part.EndPosition], part.Content);
        });

        var snapshot = doc.Chunks.ToList();
        var refused = await processor.ReprocessDocumentAsync(doc, Plan with { ChunkOverlap = Plan.MaxChunkSize });
        Assert.False(refused.Success);
        Assert.Equal(snapshot, doc.Chunks);
        var replacement = await processor.ReprocessDocumentAsync(doc, Plan with { MaxChunkSize = 35 });
        var next = Assert.IsType<Document>(replacement.Document);
        Assert.Equal(doc.Id, next.Id);
        Assert.Equal(doc.UpdatedAt, next.UpdatedAt);
        Assert.Equal(doc.FileSizeBytes, next.FileSizeBytes);
        Assert.Equal(doc.FileType, next.FileType);
        Assert.Equal(doc.SourcePath, next.SourcePath);
        Assert.All(next.Chunks, item => Assert.Equal(doc.Id, item.DocumentId));
        return doc;
    }

    [Theory]
    [InlineData("dziennik.md", "MD")]
    [InlineData("dziennik.txt", "TXT")]
    public async Task OriginalWhitespaceIsAddressableInPlainText(string name, string kind)
    {
        const string input = "  Rozdział I\r\n\r\n##  Zapis\r\nPółnoc\t\tPołudnie.\n\n";
        var doc = await ImportAsync(name, System.Text.Encoding.UTF8.GetBytes(input));
        Assert.Equal(kind, doc.FileType);
        Assert.Equal(input, doc.Content);
    }

    [Fact]
    public async Task WordTablesStayBetweenTheirOriginalParagraphs()
    {
        using var buffer = new MemoryStream();
        using (var file = WordprocessingDocument.Create(buffer, WordprocessingDocumentType.Document))
        {
            var main = file.AddMainDocumentPart();
            Word.Paragraph Text(string text) => new(new Word.Run(new Word.Text(text)));
            var table = new Word.Table(new Word.TableRow(
                new Word.TableCell(Text("Wysokość")), new Word.TableCell(Text("17 m"))));
            main.Document = new Word.Document(new Word.Body(Text("Przed tabelą"), table, Text("Po tabeli")));
            main.Document.Save();
        }
        var doc = await ImportAsync("pomiary.docx", buffer.ToArray());
        Assert.Equal("Przed tabelą\nWysokość | 17 m\nPo tabeli", doc.Content.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task HtmlKeepsParagraphBoundariesAndDecodesEntities()
    {
        var file = "<main><p>Odczyt &amp; obserwacja</p><p>Woda<br>Most</p><style>omitted</style></main>"u8.ToArray();
        var doc = await ImportAsync("stacja.html", file);
        Assert.Equal("Odczyt & obserwacja\nWoda\nMost", doc.Content);
    }

    [Fact]
    public async Task PdfPageOrderIsPreserved()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(PageSize.A4).AddText("Northern bank", 12, new PdfPoint(24, 710), font);
        builder.AddPage(PageSize.A4).AddText("Southern bank", 12, new PdfPoint(24, 710), font);
        var doc = await ImportAsync("journal.pdf", builder.Build());
        Assert.Equal("Northern bank\nSouthern bank", doc.Content.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ComparisonNeedsOnlyTextAndParameters()
    {
        var text = string.Concat(Enumerable.Repeat("Wpis z rana. Drugie zdanie. Trzecie.\n\n", 12));
        var report = Assert.IsType<ComparisonMetrics>(DocumentComparison.Measure(text, Plan, default).Value);
        var smart = Assert.IsType<PassageList>(PassageSplitter.Split(text, 25, 8, 5).Value);
        Assert.Equal(smart.Items.Count, report.SmartChunks);
        Assert.Equal(smart.Items.Sum(item => item.Length) - text.Length, report.SmartOverlap);
        Assert.Equal((report.FixedChunks - 1) * Plan.ChunkOverlap, report.FixedOverlap);
        Assert.True(DocumentComparison.Measure(text, Plan with { ChunkOverlap = 25 }, default)
            is SplitRefusal { Code: "overlap" });
    }

    public void Dispose()
    {
        if (_root.LinkTarget is null &&
            _root.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) &&
            _root.Name.StartsWith("passage-extraction-", StringComparison.Ordinal))
            _root.Delete(recursive: true);
    }
}
