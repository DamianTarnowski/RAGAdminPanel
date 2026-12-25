using System.Globalization;

namespace RAGAdminPanel.Fragments;

/// <summary>A preview is always an exact slice, even in a long document with emoji.</summary>
public readonly record struct SourceExcerpt(int Start, int End)
{
    public Range Range => Start..End;

    public static SourceExcerpt Around(string source, string query, int limit)
    {
        if (limit <= 0 || source.Length == 0) return default;
        if (source.Length <= limit) return new(0, source.Length);
        int hit = source.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (hit < 0)
        {
            foreach (var term in query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                         .OrderByDescending(term => term.Length).Take(12))
            {
                hit = source.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                if (hit >= 0) break;
            }
        }

        return At(source, hit, limit);
    }

    public static SourceExcerpt At(string source, int offset, int limit)
    {
        if (limit <= 0 || source.Length == 0) return default;
        if (source.Length <= limit) return new(0, source.Length);
        int hit = Math.Clamp(offset, 0, source.Length - 1);
        int target = Math.Clamp(hit - limit / 3, 0, source.Length - limit);
        int start = 0;
        while (start < target)
        {
            var next = start + StringInfo.GetNextTextElementLength(source.AsSpan(start));
            if (next > target)
            {
                if (next <= hit) start = next;
                break;
            }
            start = next;
        }
        int end = start;
        while (end < source.Length)
        {
            var next = end + StringInfo.GetNextTextElementLength(source.AsSpan(end));
            if (next - start > limit && end != start) break;
            end = next;
        }
        return new(start, end);
    }
}
