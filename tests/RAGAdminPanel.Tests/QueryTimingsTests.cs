using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class QueryTimingsTests
{
    [Fact]
    public void SearchesAndGenerationHaveIndependentMeansAndCounts()
    {
        var counter = new QueryTimings();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        counter.Record(a, RAGMode.Standard, new()
        {
            SearchTime = TimeSpan.FromMilliseconds(9),
            LLMGenerationTime = TimeSpan.FromMilliseconds(237),
            TotalResponseTime = TimeSpan.FromMilliseconds(270)
        });
        counter.Record(a, RAGMode.Conversational, new() { SearchTime = TimeSpan.FromMilliseconds(11) });
        var (generation, search) = counter.Read(a);
        Assert.Equal(237d, generation.AverageResponseTime);
        Assert.Equal(1, generation.TotalQueries);
        Assert.Equal(2, search.TotalSearches);
        Assert.Equal(10d, search.AverageSearchTime);
        Assert.Equal(0, counter.Read(b).Search.TotalSearches);
        search.SearchTypes.Clear();
        Assert.Equal(2, counter.Read(a).Search.SearchTypes.Count);
    }
}
