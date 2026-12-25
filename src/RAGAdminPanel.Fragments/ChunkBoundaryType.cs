namespace RAGAdminPanel.Services;

/// <summary>
/// Typ granicy chunka
/// </summary>
public enum ChunkBoundaryType
{
    /// <summary>
    /// Granica arbitralna (podział po znakach)
    /// </summary>
    Arbitrary,

    /// <summary>
    /// Granica na końcu zdania
    /// </summary>
    Sentence,

    /// <summary>
    /// Granica na końcu akapitu
    /// </summary>
    Paragraph,

    /// <summary>
    /// Granica sekcji/rozdziału
    /// </summary>
    Section,
    Word,
    Document
}
