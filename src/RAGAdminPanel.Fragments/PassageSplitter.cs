using System.Globalization;
using RAGAdminPanel.Services;

namespace RAGAdminPanel.Fragments;

/// <summary>A half-open range in the unchanged UTF-16 source. Overlap is actual, not requested.</summary>
public readonly record struct Passage(int Start, int End, int Overlap, ChunkBoundaryType Boundary)
{
    public int Length => End - Start;
    public int NewUnits => Length - Overlap;
    public Range Range => Start..End;
}

public sealed record PassageList(IReadOnlyList<Passage> Items);
public sealed record SplitRefusal(string Code, string Message);
public union SplitResult(PassageList, SplitRefusal);

/// <summary>Source offsets shared by document ingestion and the standalone browser explorer.</summary>
public static class PassageSplitter
{
    // Each passage eventually becomes an indexed row. Reject pathological layouts
    // before allocating millions of overlapping strings or calling an embedder.
    public const int MaxPassages = 100_000;

    public static SplitResult Split(string source, int maximum, int minimum, int overlap,
        bool preferBoundaries = true, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (maximum < 1)
            return new SplitRefusal("limit", "Limit fragmentu musi być dodatni.");
        if (overlap < 0 || overlap >= maximum)
            return new SplitRefusal("overlap", "Część wspólna musi być nieujemna i mniejsza od limitu.");
        if (preferBoundaries && (minimum < 0 || minimum > maximum))
            return new SplitRefusal("minimum", "Minimum musi mieścić się między zerem a limitem.");
        if (string.IsNullOrWhiteSpace(source)) return new PassageList([]);
        if (1 + (source.Length - 1) / maximum > MaxPassages) return TooMany();

        List<Passage> parts = [];
        long remainingWork = Math.Max(32L * 1024 * 1024, 4L * source.Length);
        int start = 0, covered = 0;
        while (covered < source.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (parts.Count >= MaxPassages) return TooMany();
            int window = Math.Min(maximum, source.Length - start);
            remainingWork -= window;
            if (remainingWork < 0) return TooMany();

            var (end, boundary) = FindEnd(source, covered, start + window, minimum,
                preferBoundaries, cancellationToken);
            if (end <= covered)
            {
                if (start < covered)
                {
                    // A long grapheme may fit by itself but not alongside the overlap.
                    start = covered;
                    continue;
                }
                return new SplitRefusal("text_element",
                    "Jeden znak złożony przekracza limit fragmentu. Zwiększ limit.");
            }
            parts.Add(new Passage(start, end, covered - start, boundary));
            if (end == source.Length) break;

            // Advance from a known valid boundary. Starting in the middle of
            // a surrogate, combining sequence, flag or CRLF would corrupt offsets.
            start = NextStart(source, start, end, overlap, cancellationToken);
            covered = end;
        }
        return new PassageList(parts);
    }

    private static SplitRefusal TooMany() => new("too_many",
        "Ten podział tworzy zbyt wiele fragmentów lub powtórzeń. Zwiększ limit albo zmniejsz część wspólną.");

    private static int NextStart(string text, int start, int end, int overlap, CancellationToken ct)
    {
        if (overlap == 0) return end;
        var target = Math.Max(start + 1, end - overlap);
        int index = start, steps = 0;
        while (index < target)
        {
            if ((steps++ & 1023) == 0) ct.ThrowIfCancellationRequested();
            index += StringInfo.GetNextTextElementLength(text.AsSpan(index));
        }
        return index;
    }

    private static (int End, ChunkBoundaryType Boundary) FindEnd(
        string text, int covered, int ceiling, int minimum, bool smart, CancellationToken ct)
    {
        if (ceiling == text.Length) return (ceiling, ChunkBoundaryType.Document);
        int section = 0, paragraph = 0, sentence = 0, word = 0;
        // covered is already a text-element boundary. Previously indexed
        // punctuation and whitespace must not force a one-character tail.
        int cursor = covered, lineBreaks = 0, steps = 0;
        bool terminal = false, hasText = false;
        while (cursor < ceiling)
        {
            if ((steps++ & 1023) == 0) ct.ThrowIfCancellationRequested();
            int length = StringInfo.GetNextTextElementLength(text.AsSpan(cursor));
            if (length > ceiling - cursor) break;
            char current = text[cursor];
            cursor += length;
            if (!smart) continue;

            if (!char.IsWhiteSpace(current))
            {
                lineBreaks = 0;
                hasText = true;
                if (current is '。' or '！' or '？' && cursor - covered >= minimum)
                    sentence = cursor;
                if (current is not ('”' or '’' or '"' or '»' or ')' or ']'))
                    terminal = current is '.' or '!' or '?' or '…' or '。' or '！' or '？';
                continue;
            }

            // CRLF is one text element, hence a single line ending.
            if (current is '\r' or '\n' or '\u2028' or '\u2029') lineBreaks++;
            if (!hasText || cursor - covered < minimum) continue;
            word = cursor;
            if (terminal) sentence = cursor;
            if (lineBreaks > 1 || current == '\u2029') paragraph = cursor;
            if (lineBreaks > 0 && IsHeading(text.AsSpan(cursor))) section = cursor;
        }
        if (section > 0) return (section, ChunkBoundaryType.Section);
        if (paragraph > 0) return (paragraph, ChunkBoundaryType.Paragraph);
        if (sentence > 0) return (sentence, ChunkBoundaryType.Sentence);
        if (word > 0) return (word, ChunkBoundaryType.Word);
        return (cursor, ChunkBoundaryType.Arbitrary);
    }

    private static bool IsHeading(ReadOnlySpan<char> tail)
    {
        int hashes = 0;
        while (hashes < tail.Length && hashes < 6 && tail[hashes] == '#') hashes++;
        return hashes > 0 && hashes < tail.Length && tail[hashes] is ' ' or '\t';
    }
}
