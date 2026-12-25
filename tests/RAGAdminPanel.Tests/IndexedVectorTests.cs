using RAGAdminPanel.Data;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class IndexedVectorTests
{
    [Fact]
    public void MissingOrZeroVectorsHaveNoCosineDistance()
    {
        Assert.Null(IndexedVector.Prepare(null));
        Assert.Null(IndexedVector.Prepare([]));
        Assert.Null(IndexedVector.Prepare([0f, -0f]));
        Assert.Null(IndexedVector.Prepare(new float[IndexedVector.Dimension]));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void NonFiniteStoredComponentsInvalidateTheWholeVector(float invalid)
    {
        var input = new float[IndexedVector.Dimension];
        input[0] = 1;
        input[^1] = invalid;
        Assert.Null(IndexedVector.Prepare(input));
    }

    [Fact]
    public void OnlyThePartThatWillBeWrittenContributesToDistance()
    {
        var wide = new float[IndexedVector.Dimension + 1];
        wide[^1] = 1;
        Assert.Null(IndexedVector.Prepare(wide));

        wide[^2] = -0.5f;
        wide[^1] = float.NaN;
        Assert.Equal(wide[..^1], IndexedVector.Prepare(wide));
    }

    [Fact]
    public void TheLocalModelKeepsAllItsCoordinatesAndOnlyThePaddingIsZero()
    {
        float[] local = Enumerable.Range(1, 384).Select(i => i / 384f).ToArray();
        var saved = IndexedVector.Prepare(local);
        Assert.NotNull(saved);
        Assert.Equal(1536, saved.Length);
        Assert.Equal(local, saved[..384]);
        Assert.All(saved[384..], value => Assert.Equal(0f, value));
        Assert.Equal(saved, IndexedVector.Prepare(saved));
    }
}
