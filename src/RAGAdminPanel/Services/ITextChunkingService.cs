using RAGAdminPanel.Models;
using RAGAdminPanel.Fragments;

namespace RAGAdminPanel.Services;

/// <summary>
/// Serwis do inteligentnego dzielenia tekstu na chunki
/// </summary>
public interface ITextChunkingService
{
    Task<ChunkingResult> TryChunkTextAsync(
        string text, DocumentProcessingOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dzieli tekst na chunki według zadanych opcji
    /// </summary>
    /// <param name="text">Tekst do podzielenia</param>
    /// <param name="options">Opcje chunkowania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista chunków tekstu</returns>
    Task<List<ChunkInfo>> ChunkTextAsync(
        string text,
        DocumentProcessingOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Dzieli tekst na chunki o stałym rozmiarze
    /// </summary>
    /// <param name="text">Tekst do podzielenia</param>
    /// <param name="chunkSize">Rozmiar chunka w znakach</param>
    /// <param name="overlap">Nakładanie między chunkami</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista chunków tekstu</returns>
    Task<List<ChunkInfo>> ChunkByFixedSizeAsync(
        string text,
        int chunkSize,
        int overlap,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Dzieli tekst inteligentnie po zdaniach i akapitach
    /// </summary>
    /// <param name="text">Tekst do podzielenia</param>
    /// <param name="maxChunkSize">Maksymalny rozmiar chunka</param>
    /// <param name="minChunkSize">Minimalny rozmiar chunka</param>
    /// <param name="overlap">Nakładanie między chunkami</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Lista chunków tekstu</returns>
    Task<List<ChunkInfo>> ChunkBySemanticBoundariesAsync(
        string text,
        int maxChunkSize,
        int minChunkSize,
        int overlap,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Optymalizuje chunki pod kątem embeddingów
    /// </summary>
    /// <param name="chunks">Lista chunków do optymalizacji</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Zoptymalizowane chunki</returns>
    Task<List<ChunkInfo>> OptimizeChunksForEmbeddingsAsync(
        List<ChunkInfo> chunks,
        CancellationToken cancellationToken = default);
}

public sealed record PreparedChunks(List<ChunkInfo> Chunks);
public union ChunkingResult(PreparedChunks, SplitRefusal);

/// <summary>
/// Informacje o chunku tekstu
/// </summary>
public class ChunkInfo
{
    public string Content { get; set; } = "";
    public int StartPosition { get; set; }
    public int EndPosition { get; set; }
    public Dictionary<string, object> Metadata { get; set; } = new();

    /// <summary>
    /// Długość chunka w znakach
    /// </summary>
    public int Length => Content.Length;

    /// <summary>
    /// Czy chunk zawiera kompletne zdania
    /// </summary>
    public bool HasCompleteSentences { get; set; }

    /// <summary>
    /// Liczba zdań w chunku
    /// </summary>
    public int SentenceCount { get; set; }

    /// <summary>
    /// Typ granicy chunka
    /// </summary>
    public ChunkBoundaryType BoundaryType { get; set; } = ChunkBoundaryType.Arbitrary;
}
