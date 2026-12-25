using RAGAdminPanel.Fragments;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class HybridRankingTests
{
    private static readonly DateTime Now = new(2026, 9, 20, 12, 0, 0, DateTimeKind.Utc);

    private static Document Doc(int order, double rank = 0.1) => new()
    {
        Id = new Guid(order, 0, 0, new byte[8]),
        Title = $"Pomiar {order}", Content = "Widoczność 12 km.", CreatedAt = Now,
        Metadata = new() { ["fulltext_rank"] = rank }
    };

    private static SearchResultItem Hit(Document doc, double score, int index = 0) => new()
    {
        DocumentId = doc.Id, DocumentTitle = doc.Title, SimilarityScore = score, ChunkIndex = index,
        CreatedAt = doc.CreatedAt, Content = doc.Content, StartPosition = 0, EndPosition = doc.Content.Length
    };

    [Fact]
    public void RrfUsesTheRankAmongDocumentsAndSkipsMissingVotes()
    {
        var a = Doc(3);
        var b = Doc(2);
        var c = Doc(1);
        var first = Hit(a, 0.94);
        var results = HybridRanking.Combine([first, Hit(a, 0.88, 1), Hit(b, 0.8)], [b, c],
            new() { FusionStrategy = FusionStrategy.RRF, RrfK = 7 }, "pomiar", Now);
        Assert.Equal([b.Id, a.Id, c.Id], results.Select(item => item.DocumentId));
        Assert.Equal(1d / 9 + 1d / 8, results[0].RerankScore!.Value, 12);
        Assert.Equal(1d / 8, results[1].RerankScore!.Value, 12);
        Assert.Equal(1d / 9, results[2].RerankScore!.Value, 12);
        Assert.Equal(0, results[1].ChunkIndex);
        Assert.Equal(2, results[0].Metadata["semantic_rank"]);
        Assert.Null(first.RerankScore);
        Assert.Empty(first.Metadata);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    public void RequestedLimitAppliesAfterFusion(int limit, int count)
    {
        var docs = Enumerable.Range(1, 4).Select(i => Doc(i)).ToArray();
        var result = HybridRanking.Combine(docs.Take(2).Select(d => Hit(d, 1)), docs.Skip(2),
            new() { MaxResults = limit }, "test", Now);
        Assert.Equal(count, result.Count);
    }

    [Fact]
    public void EqualPositiveTextRanksStillContributeWhenTheQueryHasOneMatch()
    {
        var doc = Doc(1, 0.6);
        var options = new SearchOptions { SemanticWeight = 0 };
        var result = Assert.Single(HybridRanking.Combine([], [doc], options, "pomiar", Now));
        Assert.Equal(1d, result.RerankScore!.Value, 12);
        Assert.Equal(1d, result.MatchInfo.Confidence, 12);
    }

    [Fact]
    public void PositiveLexicalEvidenceAndRerankerScoresSurviveFusion()
    {
        var first = Doc(3, 0.85);
        var second = Doc(1, 0.80);
        var strong = Hit(second, 0.1);
        strong.RerankScore = 0.98;
        var weak = Hit(first, 0.95);
        weak.RerankScore = 0.1;
        var options = new SearchOptions { UseReranking = true, SemanticWeight = 0.9 };
        var results = HybridRanking.Combine([strong, weak], [first, second], options, "pomiar", Now);
        Assert.Equal(second.Id, results[0].DocumentId);
        var match = results.Single(result => result.DocumentId == second.Id);
        Assert.Equal(0.8 / 0.85, Assert.IsType<double>(match.Metadata["fulltext_norm"]), 8);
        Assert.Equal(0.98, strong.RerankScore);
    }

    [Fact]
    public void KeywordHitHasAStableIdAndVerbatimExcerptNearTheActualMatch()
    {
        var doc = Doc(1);
        doc.Content = string.Concat(Enumerable.Repeat("x\U0001F6B2z\u0307", 151)) + " barometr ręczny " + new string('a', 1000);
        var hit = Assert.Single(HybridRanking.Combine([], [doc], new(), "barometr", Now));
        Assert.Equal(doc.Id, hit.Id);
        Assert.Contains("barometr", hit.Content);
        Assert.Equal(doc.Content[hit.StartPosition!.Value..hit.EndPosition!.Value], hit.Content);
        Assert.InRange(hit.Content.Length, 1, 500);
        var boundaries = System.Globalization.StringInfo.ParseCombiningCharacters(doc.Content);
        Assert.Contains(hit.StartPosition.Value, boundaries);
        Assert.Contains(hit.EndPosition.Value, boundaries);
    }

    [Fact]
    public void ContextRemovesOnlyConfirmedOverlapAndMarksAGap()
    {
        var result = PassageContext.Join([(0, 5, "abcde"), (3, 8, "defgh"), (8, 10, "ij"), (18, 19, "L")]);
        Assert.Equal("abcdefghij … L", result);
        Assert.Equal("abc … bcd", PassageContext.Join([(0, 3, "abc"), (2, 5, "bcd")]));
        Assert.Equal("tak … tak", PassageContext.Join([(null, null, "tak"), (null, null, "tak")]));
    }
}
