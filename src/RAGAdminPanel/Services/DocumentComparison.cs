using RAGAdminPanel.Fragments;
using RAGAdminPanel.Models;

namespace RAGAdminPanel.Services;

public sealed record ComparisonMetrics(
    int SmartChunks, int FixedChunks, int SmartAvgLen, int FixedAvgLen, int SmartOverlap, int FixedOverlap);

public union ComparisonResult(ComparisonMetrics, SplitRefusal);

/// <summary>Compare two layouts without inserting documents, invoking providers or creating vectors.</summary>
public static class DocumentComparison
{
    public static ComparisonResult Measure(string text, DocumentProcessingOptions options, CancellationToken ct)
    {
        SplitResult Layout(bool preferBoundaries) => PassageSplitter.Split(
            text, options.MaxChunkSize, options.MinChunkSize, options.ChunkOverlap, preferBoundaries, ct);
        var semantic = Layout(true);
        if (semantic is SplitRefusal refusal) return refusal;
        var uniform = Layout(false);
        if (uniform is SplitRefusal other) return other;
        if (semantic is not PassageList { Items.Count: > 0 } a || uniform is not PassageList { Items.Count: > 0 } b)
            return new SplitRefusal("empty_text", "Brak tekstu do porównania.");
        return new ComparisonMetrics(a.Items.Count, b.Items.Count,
            (int)Math.Round(a.Items.Average(item => item.Length)),
            (int)Math.Round(b.Items.Average(item => item.Length)),
            a.Items.Sum(item => item.Overlap), b.Items.Sum(item => item.Overlap));
    }
}
