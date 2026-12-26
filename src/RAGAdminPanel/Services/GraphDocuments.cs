using Neo4j.Driver;
using System.Text.Json;

namespace RAGAdminPanel.Services;

public sealed record GraphPassage(string Id, int? Index, int? Start, int? End, string Excerpt);
public sealed record GraphSource(string Id, string Title, int Count, int? Units, IReadOnlyList<GraphPassage> Passages);

internal static class GraphLibrary
{
    internal const int SourceLimit = 30;
    internal const int SampleLimit = 12;

    // Project plain fields. A browser never needs a database driver object.
    internal static async Task<IReadOnlyList<GraphSource>> ReadAsync(
        IGraphDatabaseService graph, CancellationToken cancellationToken)
    {
        const string query = """
            MATCH (d:Document {tenantId: $tenantId})
            WITH d ORDER BY d.createdAt DESC, d.id LIMIT $sources
            CALL (d) {
                MATCH (d)-[:CONTAINS]->(c:Chunk {tenantId: $tenantId})
                WITH c ORDER BY c.chunkIndex, c.id LIMIT $samples
                RETURN collect(c { .id, .chunkIndex, .startPosition, .endPosition,
                    excerpt: substring(coalesce(c.content, ''), 0, 211) }) AS parts
            }
            RETURN d.id AS id, coalesce(d.title, '') AS title, d.sourceUnits AS units, parts,
                COUNT { (d)-[:CONTAINS]->(:Chunk {tenantId: $tenantId}) } AS total
            ORDER BY d.createdAt DESC, d.id
            """;
        var snapshot = await graph.ExecuteCypherQueryAsync(query,
            new() { ["sources"] = SourceLimit, ["samples"] = SampleLimit }, cancellationToken);
        if (snapshot.Failed) throw new InvalidOperationException("The graph could not be read.");
        return snapshot.Records.Select(row =>
        {
            var samples = row["parts"].As<List<Dictionary<string, object>>>();
            var passages = samples.Select(part => new GraphPassage(
                part["id"].As<string>(),
                part.GetValueOrDefault("chunkIndex")?.As<int>(), part.GetValueOrDefault("startPosition")?.As<int>(), part.GetValueOrDefault("endPosition")?.As<int>(),
                Excerpt(part["excerpt"].As<string>()))).ToList();
            return new GraphSource(row["id"].As<string>(), row["title"].As<string>(), row["total"].As<int>(),
                row.GetValueOrDefault("units")?.As<int>(), passages);
        }).ToList();
    }

    private static string Excerpt(string text)
    {
        if (text.Length <= 210) return text;
        var cut = text.LastIndexOfAny([' ', '\n', '\t'], 209);
        if (cut < 120)
            cut = System.Globalization.StringInfo.ParseCombiningCharacters(text).Last(offset => offset <= 210);
        return text[..cut].TrimEnd() + "…";
    }

    internal static string Cell(object? value) => value switch
    {
        null => "∅",
        INode node => JsonSerializer.Serialize(new { node.Labels, node.Properties }),
        IRelationship edge => JsonSerializer.Serialize(new { edge.Type, edge.Properties }),
        IPath path => string.Join(" · ", path.Nodes.Select(Cell)),
        string text => text,
        System.Collections.IDictionary fields => JsonSerializer.Serialize(fields),
        System.Collections.IEnumerable list => string.Join(", ", list.Cast<object?>().Select(Cell)),
        _ => value.ToString() ?? string.Empty
    };
}
