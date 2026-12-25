using System.Text;

namespace RAGAdminPanel.Fragments;

public static class PassageContext
{
    /// <summary>Remove an overlap only when both offsets and source text agree.</summary>
    public static string Join(IEnumerable<(int? Start, int? End, string Content)> parts)
    {
        var result = new StringBuilder();
        int? previousEnd = null;
        ReadOnlySpan<char> previous = [];
        foreach (var (start, end, content) in parts)
        {
            var known = start >= 0 && end > start && end - start == content.Length;
            int skip = 0;
            if (result.Length > 0)
            {
                var overlap = previousEnd - start;
                if (known && overlap is int n && n >= 0 && n <= previous.Length && n <= content.Length &&
                    previous[^n..].SequenceEqual(content.AsSpan(0, n)))
                    skip = n;
                else
                    result.Append(" … ");
            }
            result.Append(content.AsSpan(skip));
            previous = content;
            previousEnd = known ? end : null;
        }
        return result.ToString();
    }
}
