#pragma warning disable SKEXP0001 // Experimental API usage

using Microsoft.Extensions.AI;
using Microsoft.SemanticKernel.Embeddings;

namespace RAGAdminPanel.Services;

/// <summary>
/// Lokalny serwis embeddingów używający SmartComponents
/// </summary>
public class LocalEmbeddingService : IEmbeddingService
{
    private readonly ITextEmbeddingGenerationService _embeddingService;
    private readonly ILogger<LocalEmbeddingService> _logger;

    public LocalEmbeddingService(
        ITextEmbeddingGenerationService embeddingService,
        ILogger<LocalEmbeddingService> logger)
    {
        _embeddingService = embeddingService;
        _logger = logger;
    }

    public async Task<ReadOnlyMemory<float>?> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogDebug("Generowanie lokalnego embeddingu dla tekstu o długości: {Length}", text.Length);
            
            var embeddings = await _embeddingService.GenerateEmbeddingsAsync([text], cancellationToken: cancellationToken);
            return embeddings.First();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas generowania lokalnego embeddingu");
            return null;
        }
    }

    public async Task<IList<ReadOnlyMemory<float>>> GenerateEmbeddingsAsync(IList<string> texts, CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogDebug("Generowanie {Count} lokalnych embeddingów", texts.Count);
            
            return await _embeddingService.GenerateEmbeddingsAsync(texts, cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas generowania lokalnych embeddingów");
            throw;
        }
    }

    public EmbeddingProviderInfo GetProviderInfo()
    {
        return new EmbeddingProviderInfo(
            Name: "Local SmartComponents",
            ModelName: "all-MiniLM-L6-v2",
            Dimensions: 384,
            IsLocal: true,
            Description: "Lokalny model embeddingów ONNX - szybki, bezpieczny, bez kosztów API"
        );
    }

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        // Lokalny serwis jest zawsze dostępny
        return Task.FromResult(true);
    }
}