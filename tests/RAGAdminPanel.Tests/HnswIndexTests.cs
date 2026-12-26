using RAGAdminPanel.Data;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class HnswIndexTests
{
    [Theory]
    [InlineData(2, 4)]
    [InlineData(4, 8)]
    [InlineData(16, 64)]
    [InlineData(100, 200)]
    [InlineData(100, 1000)]
    public void Valid_settings_keep_the_requested_values(int m, int candidates)
    {
        var plan = HnswIndex.Plan(m, candidates);
        Assert.True(plan is HnswBuild build && build.Neighbors == m && build.Candidates == candidates);
    }

    [Theory]
    [InlineData(1, 64)]
    [InlineData(101, 512)]
    [InlineData(4, 7)]
    [InlineData(16, 31)]
    [InlineData(100, 199)]
    [InlineData(64, 1001)]
    public void Invalid_settings_are_refused_before_any_database_io(int m, int candidates)
    {
        Assert.True(HnswIndex.Plan(m, candidates) is HnswRefusal);
    }
}
