using System.Text.Json;
using RAGAdminPanel.Fragments;
using RAGAdminPanel.Models;

namespace RAGAdminPanel.Services;

/// <summary>Fuse document ranks. Multiple passages of a document receive one vote per list.</summary>
internal static class HybridRanking
{
    internal static List<SearchResultItem> Combine(
        IEnumerable<SearchResultItem> semantic, IEnumerable<Document> lexical,
        SearchOptions options, string query, DateTime utcNow)
    {
        if (options.MaxResults <= 0) return [];

        var passages = semantic.DistinctBy(item => item.DocumentId).ToArray();
        var documents = lexical.DistinctBy(doc => doc.Id).ToArray();
        var semanticRanks = passages.Select((item, index) => (item.DocumentId, Rank: index + 1))
            .ToDictionary(item => item.DocumentId, item => item.Rank);
        var textRanks = documents.Select((document, index) => (document.Id, Rank: index + 1))
            .ToDictionary(item => item.Id, item => item.Rank);

        var raw = documents.ToDictionary(doc => doc.Id, TextRank);
        var maximum = raw.Count == 0 ? 0 : raw.Values.Max();
        var weight = double.IsFinite(options.SemanticWeight) ? Math.Clamp(options.SemanticWeight, 0, 1) : 0.7;
        double k = Math.Max(1, options.RrfK);

        // A lexical-only hit needs the passage around the matching term, not
        // necessarily the first few hundred characters of a document.
        var candidates = passages.Select(item => item.CopyForRanking()).ToList();
        foreach (var document in documents)
        {
            if (semanticRanks.ContainsKey(document.Id)) continue;
            var excerpt = SourceExcerpt.Around(document.Content, query, 500);
            candidates.Add(new SearchResultItem
            {
                Id = document.Id,
                DocumentId = document.Id,
                DocumentTitle = document.Title,
                Content = document.Content[excerpt.Range],
                StartPosition = excerpt.Start,
                EndPosition = excerpt.End,
                DocumentType = document.FileType,
                CreatedAt = document.CreatedAt,
                MatchInfo = new() { MatchType = MatchType.Keyword }
            });
        }

        foreach (var candidate in candidates)
        {
            var id = candidate.DocumentId;
            var semanticRank = semanticRanks.GetValueOrDefault(id);
            var textRank = textRanks.GetValueOrDefault(id);
            double text = 0;
            if (raw.TryGetValue(id, out var score))
            {
                text = score > 0 && maximum > 0 ? score / maximum : 0;
                if (semanticRank == 0) candidate.MatchInfo.Confidence = text;
                candidate.MatchInfo.MatchType = semanticRank > 0 ? MatchType.Hybrid : MatchType.Keyword;
            }

            if (semanticRank > 0) candidate.Metadata["semantic_rank"] = semanticRank;
            if (textRank > 0) candidate.Metadata["fulltext_position"] = textRank;
            candidate.Metadata["fulltext_norm"] = text;

            if (options.FusionStrategy == FusionStrategy.RRF)
            {
                candidate.RerankScore = (semanticRank == 0 ? 0 : 1 / (k + semanticRank))
                    + (textRank == 0 ? 0 : 1 / (k + textRank));
            }
            else
            {
                // Preserve the existing recency boost on a normalized scale.
                var recency = Math.Clamp(1 - (utcNow - candidate.CreatedAt).TotalDays / 365, 0, 1);
                double signal = options.UseReranking && candidate.RerankScore is double reranked
                    ? reranked : candidate.SimilarityScore;
                var similarity = double.IsFinite(signal) ? Math.Clamp(signal, 0, 1) : 0;
                candidate.RerankScore = (weight * similarity + (1 - weight) * text + 0.15 * recency) / 1.15;
            }
        }

        return [.. candidates.OrderByDescending(item => item.RerankScore)
            .ThenBy(item => item.DocumentId).Take(options.MaxResults)];
    }

    private static double TextRank(Document document)
    {
        if (!document.Metadata.TryGetValue("fulltext_rank", out var value)) return 0;
        return value switch
        {
            double d when double.IsFinite(d) => d,
            float f when float.IsFinite(f) => f,
            JsonElement { ValueKind: JsonValueKind.Number } number
                when number.TryGetDouble(out var rank) && double.IsFinite(rank) => rank,
            _ => 0
        };
    }
}
