using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class SourceRangeTests
{
    private readonly TextChunkingService _service = new(NullLogger<TextChunkingService>.Instance);

    private static void Verify(string text, List<ChunkInfo> chunks, int limit, int overlap)
    {
        Assert.NotEmpty(chunks);
        var boundaries = StringInfo.ParseCombiningCharacters(text).ToHashSet();
        boundaries.Add(text.Length);
        int covered = 0;
        for (int i = 0; i < chunks.Count; i++)
        {
            var part = chunks[i];
            Assert.InRange(part.StartPosition, Math.Max(0, covered - overlap), covered);
            Assert.InRange(part.EndPosition, covered + 1, text.Length);
            Assert.Contains(part.StartPosition, boundaries);
            Assert.Contains(part.EndPosition, boundaries);
            Assert.Equal(text[part.StartPosition..part.EndPosition], part.Content);
            Assert.InRange(part.Length, 1, limit);
            Assert.Equal(i, part.Metadata["chunkIndex"]);
            covered = part.EndPosition;
        }
        Assert.Equal(text.Length, covered);
    }

    [Fact]
    public async Task ReachingTheEndDoesNotGenerateAnotherCopyOfTheSuffix()
    {
        const string text = "abcdefghijklmnop";
        var parts = await _service.ChunkByFixedSizeAsync(text, 16, 5);
        Assert.Single(parts);
        Verify(text, parts, 16, 5);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChunkContentIsAnExactSliceOfTheInput(bool smart)
    {
        const string text = "  Rozdział I\r\n\r\n\r\n  Próg\tzwrotu.  Opis stanu.\r\n\r\n# Wynik\n\nZestaw A.   Zestaw B.\n";
        var parts = await _service.ChunkTextAsync(text, new DocumentProcessingOptions
        {
            MaxChunkSize = 29, MinChunkSize = 8, ChunkOverlap = 5, UseSmartChunking = smart
        });
        Verify(text, parts, 29, 5);
    }

    [Fact]
    public async Task LongSentenceWithoutSpacesRespectsHardLimit()
    {
        var text = new string('x', 617);
        var parts = await _service.ChunkBySemanticBoundariesAsync(text, 80, 17, 7);
        Verify(text, parts, 80, 7);
    }

    [Fact]
    public async Task ShortAnswersAndTheLastSentenceStayRetrievable()
    {
        var parts = await _service.ChunkTextAsync("Tak.", new DocumentProcessingOptions
        {
            MaxChunkSize = 50, MinChunkSize = 20, ChunkOverlap = 4
        });
        Assert.Equal("Tak.", Assert.Single(parts).Content);
    }

    [Theory]
    [InlineData("1234567\U0001F6B2trasa 42 km")]
    [InlineData("1234567z\u0307o\u0301łty szlak")]
    [InlineData("1234567\r\nNastępny wpis")]
    [InlineData("abcdef\U0001F469\u200D\U0001F4BBpraca w chmurze")]
    public async Task EdgesAreWholeTextElements(string text)
    {
        var parts = await _service.ChunkByFixedSizeAsync(text, 8, 2);
        Verify(text, parts, 8, 2);
    }

    [Fact]
    public async Task CancellationIsObservedBeforeWorkStarts()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _service.ChunkByFixedSizeAsync("przykład", 12, 3, source.Token));
    }
}
