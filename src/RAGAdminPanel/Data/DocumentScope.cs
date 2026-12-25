using System.Text;
using Npgsql;
using RAGAdminPanel.Services;

namespace RAGAdminPanel.Data;

/// <summary>Apply the same document constraints to both queries before their limits.</summary>
internal static class DocumentScope
{
    // Both statements alias documents as d. Only constant SQL goes into this
    // builder. The values, including literal search terms, are parameters.
    internal static string Where(Guid tenant, SearchOptions options, List<object> parameters)
    {
        var where = new StringBuilder("d.tenant_id = @scope_tenant");
        parameters.Add(new NpgsqlParameter("scope_tenant", tenant));
        if (options.BotId is Guid bot)
        {
            where.Append("""
                 AND EXISTS (
                    SELECT 1 FROM bot_documents bd
                    WHERE bd.tenant_id = d.tenant_id AND bd.document_id = d.id AND bd.bot_id = @scope_bot
                 )
                """);
            parameters.Add(new NpgsqlParameter("scope_bot", bot));
        }
        if (options.DocumentTypes.Count > 0)
        {
            where.Append(" AND d.file_type = ANY(@scope_types)");
            parameters.Add(new NpgsqlParameter("scope_types", options.DocumentTypes.Distinct().ToArray()));
        }
        if (options.FileTypes.Count > 0)
        {
            where.Append(" AND lower(ltrim(d.file_type, '.')) = ANY(@scope_extensions)");
            var types = options.FileTypes.Select(x => x.Trim().TrimStart('.').ToLowerInvariant()).Distinct().ToArray();
            parameters.Add(new NpgsqlParameter("scope_extensions", types));
        }

        string[] titles = [.. options.TitleIncludes.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct()];
        if (titles.Length > 0)
        {
            where.Append("""
                 AND EXISTS (
                    SELECT 1 FROM unnest(@scope_titles) AS filter(term)
                    WHERE strpos(lower(d.title), lower(filter.term)) > 0
                 )
                """);
            parameters.Add(new NpgsqlParameter("scope_titles", titles));
        }
        if (options.CreatedAfter is DateTime after)
        {
            where.Append(" AND d.created_at >= @scope_after");
            parameters.Add(new NpgsqlParameter("scope_after", Utc(after)));
        }
        if (options.DocCreatedAfter is DateTime from)
        {
            where.Append(" AND d.created_at >= @scope_from");
            parameters.Add(new NpgsqlParameter("scope_from", Utc(from)));
        }
        if (options.DocCreatedBefore is DateTime to)
        {
            where.Append(" AND d.created_at <= @scope_to");
            parameters.Add(new NpgsqlParameter("scope_to", Utc(to)));
        }
        return where.ToString();
    }

    private static DateTime Utc(DateTime time) => time.Kind == DateTimeKind.Local
        ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);
}
