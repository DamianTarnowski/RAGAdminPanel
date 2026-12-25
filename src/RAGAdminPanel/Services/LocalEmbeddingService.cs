using SmartComponents.LocalEmbeddings;

namespace RAGAdminPanel.Services;

/// <summary>One local ONNX model per host, independent of optional cloud providers.</summary>
public sealed class LocalTextEncoder : IDisposable
{
    private LocalEmbedder? _model;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Lock _lifetime = new();
    private int _users;
    private bool _disposed;

    private static string ModelFile(string name) =>
        Path.Combine(AppContext.BaseDirectory, "LocalEmbeddingsModel", "default", name);

    public async Task<bool> IsAvailableAsync(CancellationToken ct)
    {
        if (!File.Exists(ModelFile("model.onnx")) || !File.Exists(ModelFile("vocab.txt"))) return false;
        try { return await UseAsync(model => model.Dimensions > 0, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    public async Task<IList<ReadOnlyMemory<float>>> EncodeAsync(IList<string> texts, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        List<ReadOnlyMemory<float>> result = new(texts.Count);
        foreach (var text in texts)
        {
            // Queue one input, not a document. Interactive searches can take a
            // turn between passages without running two native calls at once.
            result.Add(await UseAsync(model => model.Embed(text).Values.ToArray(), ct).ConfigureAwait(false));
        }
        return result;
    }

    private async Task<T> UseAsync<T>(Func<LocalEmbedder, T> operation, CancellationToken ct)
    {
        lock (_lifetime)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _users++;
        }
        try
        {
            await _turn.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    lock (_lifetime) ObjectDisposedException.ThrowIf(_disposed, this);
                    // Do not cache an initialization failure for the host's lifetime.
                    return operation(_model ??= new LocalEmbedder());
                }, ct).ConfigureAwait(false);
            }
            finally { _turn.Release(); }
        }
        finally
        {
            lock (_lifetime)
            {
                _users--;
                if (_users == 0 && _disposed) ReleaseResources();
            }
        }
    }

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed) return;
            _disposed = true;
            if (_users == 0) ReleaseResources();
        }
    }

    private void ReleaseResources()
    {
        _model?.Dispose();
        _turn.Dispose();
    }
}

public sealed class LocalEmbeddingService(LocalTextEncoder encoder, ILogger<LocalEmbeddingService> logger)
    : IEmbeddingService
{
    public async Task<ReadOnlyMemory<float>?> GenerateEmbeddingAsync(
        string text, CancellationToken cancellationToken = default)
    {
        try { return (await encoder.EncodeAsync([text], cancellationToken))[0]; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogError("Nie udało się obliczyć lokalnego wektora ({Kind}).", ex.GetType().Name);
            return null;
        }
    }

    public Task<IList<ReadOnlyMemory<float>>> GenerateEmbeddingsAsync(
        IList<string> texts, CancellationToken cancellationToken = default) =>
        encoder.EncodeAsync(texts, cancellationToken);

    public EmbeddingProviderInfo GetProviderInfo() => new(
        Name: "Local SmartComponents", ModelName: "bge-micro-v2", Dimensions: 384, IsLocal: true,
        Description: "Lokalny model ONNX dostarczany przez SmartComponents.");

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) =>
        encoder.IsAvailableAsync(cancellationToken);
}
