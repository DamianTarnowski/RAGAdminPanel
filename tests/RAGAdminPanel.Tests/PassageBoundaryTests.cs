using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using RAGAdminPanel.Fragments;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class PassageBoundaryTests
{
    [Theory]
    [InlineData(0, 0, 0, "limit")]
    [InlineData(-5, 0, 0, "limit")]
    [InlineData(9, -1, 0, "minimum")]
    [InlineData(5, 7, 0, "minimum")]
    [InlineData(7, 1, -2, "overlap")]
    [InlineData(4, 1, 4, "overlap")]
    [InlineData(4, 1, 5, "overlap")]
    public async Task InvalidPlanReturnsAnExplanationWithoutSchedulingWork(int max, int min, int overlap, string code)
    {
        var service = new TextChunkingService(NullLogger<TextChunkingService>.Instance);
        var result = await service.TryChunkTextAsync("Przykładowy wpis.", new()
        {
            MaxChunkSize = max, MinChunkSize = min, ChunkOverlap = overlap
        });
        var refusal = Assert.IsType<SplitRefusal>(result.Value);
        Assert.Equal(code, refusal.Code);
        Assert.False(string.IsNullOrWhiteSpace(refusal.Message));
    }

    [Fact]
    public void LargeTextElementCanDisplaceOverlapButNeverSplits()
    {
        const string text = "abcde\U0001F469\u200d\U0001F4BBxyz";
        var parts = Assert.IsType<PassageList>(PassageSplitter.Split(text, 5, 0, 4, false).Value).Items;
        Assert.Equal("\U0001F469\u200d\U0001F4BB", text[parts[1].Range]);
        Assert.Equal(0, parts[1].Overlap);
        Assert.True(PassageSplitter.Split(text, 4, 0, 2) is SplitRefusal { Code: "text_element" });
        Assert.True(PassageSplitter.Split(new string('x', PassageSplitter.MaxPassages + 1), 1, 0, 0)
            is SplitRefusal { Code: "too_many" });
    }

    [Theory]
    [InlineData(".\n\n")]
    [InlineData(".  ")]
    [InlineData(".\n\n# Tytuł\n")]
    public void OverlapDoesNotCountTowardThePreferredAmountOfNewText(string separator)
    {
        var text = new string('a', 48) + separator + new string('b', 100);
        var parts = Assert.IsType<PassageList>(PassageSplitter.Split(text, 50, 10, 20).Value).Items;
        Assert.All(parts.SkipLast(1), item => Assert.True(item.NewUnits >= 10));
    }

    [Fact]
    public void IdeographicPunctuationDoesNotNeedAFollowingSpace()
    {
        const string text = "这是第一句话。这是第二句话。这是第三句话。";
        var parts = Assert.IsType<PassageList>(PassageSplitter.Split(text, 15, 5, 0).Value).Items;
        Assert.Equal(ChunkBoundaryType.Sentence, parts[0].Boundary);
        Assert.Equal("这是第一句话。这是第二句话。", text[parts[0].Range]);
    }

    [Theory]
    [InlineData("Cena 2.0 i 3.1", 0)]
    [InlineData("Punkt pierwszy. Punkt drugi. Początek", 2)]
    [InlineData("...", 0)]
    [InlineData("Wynik?!", 1)]
    [InlineData("甲。乙。", 2)]
    public async Task DescribingFragmentsPreservesExactTextAndIgnoresDecimalPoints(string text, int sentences)
    {
        var service = new TextChunkingService(NullLogger<TextChunkingService>.Instance);
        var original = new ChunkInfo { Content = text, EndPosition = text.Length, Metadata = new() { ["source"] = "page" } };
        var described = Assert.Single(await service.OptimizeChunksForEmbeddingsAsync([original]));
        Assert.Equal(text, described.Content);
        Assert.Equal("page", described.Metadata["source"]);
        Assert.False(original.Metadata.ContainsKey("optimized"));
        Assert.Equal(sentences, described.SentenceCount);
        Assert.Equal(sentences > 0, described.HasCompleteSentences);
    }

    [Fact]
    public void UnicodeLayoutsReconstructEveryInputWithoutGaps()
    {
        // Include combining marks, flags, CRLF and repeated paragraphs.
        string[] units = ["a", "ż", " ", "ę", ".", "\t", "\r\n", "a\u0301", "\U0001F1F5\U0001F1F1",
            "\U0001F1E9\U0001F1EA", "\U0001F469\u200d\U0001F4BB", "\n\n# Wpis\n"];
        var random = new Random(23551);
        for (int attempt = 0; attempt < 400; attempt++)
        {
            var text = "X" + string.Concat(Enumerable.Range(0, random.Next(5, 100)).Select(_ => units[random.Next(units.Length)]));
            int maximum = random.Next(5, 47);
            int overlap = random.Next(maximum);
            var outcome = PassageSplitter.Split(text, maximum, random.Next(maximum), overlap, attempt % 2 == 0);
            var parts = Assert.IsType<PassageList>(outcome.Value).Items;
            var valid = StringInfo.ParseCombiningCharacters(text).ToHashSet();
            valid.Add(text.Length);
            int previous = 0;
            foreach (var item in parts)
            {
                Assert.Contains(item.Start, valid);
                Assert.Contains(item.End, valid);
                Assert.InRange(item.Length, 1, maximum);
                Assert.InRange(item.Overlap, 0, overlap);
                Assert.Equal(previous, item.Start + item.Overlap);
                Assert.True(item.NewUnits > 0);
                previous = item.End;
            }
            Assert.Equal(text.Length, previous);
        }
    }
}
