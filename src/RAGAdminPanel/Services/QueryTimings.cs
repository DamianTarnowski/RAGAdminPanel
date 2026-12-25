namespace RAGAdminPanel.Services;

/// <summary>Actual timings for completed non-streaming requests in the current scope.</summary>
internal sealed class QueryTimings
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Counters> _series = [];

    private sealed class Counters
    {
        public int Searches;
        public int Generations;
        public double SearchMs;
        public double GenerationMs;
        public Dictionary<string, int> SearchModes { get; } = [];
        public Dictionary<string, int> GenerationModes { get; } = [];
    }

    public void Record(Guid tenantId, RAGMode mode, RAGPerformanceMetrics metrics)
    {
        var label = mode.ToString();
        lock (_gate)
        {
            if (!_series.TryGetValue(tenantId, out var item))
                _series[tenantId] = item = new Counters();
            item.Searches++;
            item.SearchMs += metrics.SearchTime.TotalMilliseconds;
            item.SearchModes[label] = item.SearchModes.GetValueOrDefault(label) + 1;
            if (metrics.LLMGenerationTime <= TimeSpan.Zero) return;
            item.Generations++;
            item.GenerationMs += metrics.LLMGenerationTime.TotalMilliseconds;
            item.GenerationModes[label] = item.GenerationModes.GetValueOrDefault(label) + 1;
        }
    }

    public (LLMStatistics Generation, SearchStatistics Search) Read(Guid tenantId)
    {
        lock (_gate)
        {
            if (!_series.TryGetValue(tenantId, out var item)) return (new(), new());
            var generation = new LLMStatistics
            {
                TotalQueries = item.Generations,
                AverageResponseTime = item.Generations == 0 ? 0 : item.GenerationMs / item.Generations,
                QueryTypes = new(item.GenerationModes)
            };
            var search = new SearchStatistics
            {
                TotalSearches = item.Searches,
                AverageSearchTime = item.SearchMs / item.Searches,
                SearchTypes = new(item.SearchModes)
            };
            return (generation, search);
        }
    }
}
