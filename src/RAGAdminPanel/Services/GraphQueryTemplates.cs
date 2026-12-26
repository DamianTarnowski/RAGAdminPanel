namespace RAGAdminPanel.Services;

public static class GraphQueryTemplates
{
    /// <summary>
    /// Buduje bezpieczne zapytanie Cypher do znalezienia powiązanych encji.
    /// maxHops i limit są clampowane po stronie serwera i wstawiane do zapytania jako liczby stałe,
    /// a wartości tekstowe przekazywane są wyłącznie jako parametry.
    /// </summary>
    public static string BuildRelatedEntitiesCypher(int maxHops, int limit)
    {
        var hops = Math.Clamp(maxHops, 1, 3);
        var lim = Math.Clamp(limit, 5, 30);
        // Używamy podwójnych klamerek dla interpolacji stringów w miejscu wywołania (C# $@)
        // oraz parametrów Cypher dla wartości tekstowych.
        var cypher = $@"MATCH (e:Entity {{Name: $name, tenantId: $tenantId}})
OPTIONAL MATCH path = (e)-[:RELATED_TO*1..{hops}]-(e2:Entity)
WHERE all(n IN nodes(path) WHERE n.tenantId = $tenantId)
WITH e, collect(distinct e2.Name) AS related
RETURN e.Name AS name, related[0..{lim}] AS related";
        return cypher;
    }
}




