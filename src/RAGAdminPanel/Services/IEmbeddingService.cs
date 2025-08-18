using Microsoft.Extensions.AI;

namespace RAGAdminPanel.Services;

/// <summary>
/// Interface do zarządzania embeddingami - umożliwia przełączanie między lokalnymi a cloud
/// </summary>
public interface IEmbeddingService
{
    /// <summary>
    /// Generuje embeddingi dla podanego tekstu
    /// </summary>
    Task<ReadOnlyMemory<float>?> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Generuje embeddingi dla wielu tekstów
    /// </summary>
    Task<IList<ReadOnlyMemory<float>>> GenerateEmbeddingsAsync(IList<string> texts, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Zwraca informacje o używanym modelu embeddingów
    /// </summary>
    EmbeddingProviderInfo GetProviderInfo();
    
    /// <summary>
    /// Sprawdza czy serwis jest dostępny (ma API key itp.)
    /// </summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Informacje o providerze embeddingów
/// </summary>
public record EmbeddingProviderInfo(
    string Name,
    string ModelName, 
    int Dimensions,
    bool IsLocal,
    string Description);