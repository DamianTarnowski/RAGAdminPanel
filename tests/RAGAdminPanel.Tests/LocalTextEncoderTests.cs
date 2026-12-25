using Microsoft.Extensions.Logging.Abstractions;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class LocalTextEncoderTests
{
    [Fact]
    public async Task SingleAndBatchedCallsUseTheSameRealModel()
    {
        using var encoder = new LocalTextEncoder();
        Assert.True(await encoder.IsAvailableAsync(default));
        const string input = "Obserwacje ptaków nad rzeką.";
        var batch = encoder.EncodeAsync([input, "Pomiary opadu.", input], default);
        var single = encoder.EncodeAsync([input], default);
        await Task.WhenAll(batch, single);
        var all = await batch;
        var vector = Assert.Single(await single).ToArray();
        Assert.Equal(384, vector.Length);
        Assert.Equal(vector, all[0].ToArray());
        Assert.Equal(vector, all[2].ToArray());
        Assert.False(all[1].Span.SequenceEqual(vector));
    }

    [Fact]
    public async Task ClosingTheHostDoesNotDisposeTheNativeSessionDuringUse()
    {
        using var encoder = new LocalTextEncoder();
        Assert.True(await encoder.IsAvailableAsync(default));
        var pending = encoder.EncodeAsync(Enumerable.Repeat("Pomiar wykonany o świcie.", 16).ToArray(), default);
        encoder.Dispose();
        try { Assert.Equal(16, (await pending).Count); }
        catch (ObjectDisposedException ex)
        {
            Assert.Contains(nameof(LocalTextEncoder), ex.ObjectName);
        }
        await Assert.ThrowsAsync<ObjectDisposedException>(() => encoder.EncodeAsync(["kolejne zapytanie"], default));
        Assert.False(await encoder.IsAvailableAsync(default));
    }

    [Fact]
    public async Task CancellingServiceRequestsDoesNotTurnThemIntoEmptyResults()
    {
        using var encoder = new LocalTextEncoder();
        var service = new LocalEmbeddingService(encoder, NullLogger<LocalEmbeddingService>.Instance);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GenerateEmbeddingAsync("rzeka", stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GenerateEmbeddingsAsync(["rzeka"], stop.Token));
    }

    [Fact]
    public async Task OfflineSearchCanUseTextButIndexingCannotReportAPartialSuccess()
    {
        using var encoder = new LocalTextEncoder();
        var service = new LocalEmbeddingService(encoder, NullLogger<LocalEmbeddingService>.Instance);
        encoder.Dispose();
        Assert.Null(await service.GenerateEmbeddingAsync("opady"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            service.GenerateEmbeddingsAsync(["opady", "wiatr"]));
    }

    [Fact]
    public async Task CancellingABatchLeavesTheEncoderUsable()
    {
        using var encoder = new LocalTextEncoder();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            encoder.EncodeAsync(["przerwane"], cancelled.Token));
        Assert.Equal(384, Assert.Single(await encoder.EncodeAsync(["poranek"], default)).Length);
    }
}
