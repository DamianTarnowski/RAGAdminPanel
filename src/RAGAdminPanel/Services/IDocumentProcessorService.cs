using RAGAdminPanel.Models;
using Microsoft.AspNetCore.Components.Forms;

namespace RAGAdminPanel.Services;

/// <summary>
/// Serwis do przetwarzania dokumentów i ekstrakcji tekstu
/// </summary>
public interface IDocumentProcessorService
{
    /// <summary>
    /// Przetwarza dokument z pliku
    /// </summary>
    /// <param name="file">Plik przesłany przez użytkownika</param>
    /// <param name="options">Opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Wynik przetwarzania dokumentu</returns>
    Task<DocumentProcessingResult> ProcessDocumentAsync(
        IBrowserFile file, 
        DocumentProcessingOptions? options = null,
        CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Przetwarza dokument z ścieżki do pliku
    /// </summary>
    /// <param name="filePath">Ścieżka do pliku</param>
    /// <param name="options">Opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Wynik przetwarzania dokumentu</returns>
    Task<DocumentProcessingResult> ProcessDocumentAsync(
        string filePath,
        DocumentProcessingOptions? options = null,
        CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Przetwarza tekst bezpośrednio (bez pliku)
    /// </summary>
    /// <param name="text">Tekst do przetworzenia</param>
    /// <param name="title">Tytuł dokumentu</param>
    /// <param name="options">Opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Wynik przetwarzania dokumentu</returns>
    Task<DocumentProcessingResult> ProcessTextAsync(
        string text,
        string title,
        DocumentProcessingOptions? options = null,
        CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Sprawdza czy plik jest obsługiwany
    /// </summary>
    /// <param name="fileName">Nazwa pliku</param>
    /// <returns>True jeśli plik jest obsługiwany</returns>
    bool IsFileSupported(string fileName);
    
    /// <summary>
    /// Pobiera listę obsługiwanych rozszerzeń plików
    /// </summary>
    /// <returns>Lista rozszerzeń</returns>
    IReadOnlyList<string> GetSupportedExtensions();
    
    /// <summary>
    /// Ekstraktuje tylko tekst z pliku (bez chunkowania)
    /// </summary>
    /// <param name="file">Plik do przetworzenia</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Wyekstraktowany tekst</returns>
    Task<string> ExtractTextAsync(IBrowserFile file, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Ponownie przetwarza dokument z nowymi opcjami
    /// </summary>
    /// <param name="document">Istniejący dokument</param>
    /// <param name="options">Nowe opcje przetwarzania</param>
    /// <param name="cancellationToken">Token anulowania</param>
    /// <returns>Ponownie przetworzony dokument</returns>
    Task<DocumentProcessingResult> ReprocessDocumentAsync(
        Models.Document document,
        DocumentProcessingOptions options,
        CancellationToken cancellationToken = default);
}
