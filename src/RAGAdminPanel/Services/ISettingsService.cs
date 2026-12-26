using RAGAdminPanel.Data.Entities;

namespace RAGAdminPanel.Services;

public sealed record ProfileRevision(Guid Id, DateTime UpdatedAt)
{
    internal static ProfileRevision? From(UiSettingsEntity? row) =>
        row is null ? null : new(row.Id, row.UpdatedAt);
}

public sealed record ProfileStored(ProfileRevision Revision);
public sealed record ProfileChanged;
public sealed record OrganizationChanged;
public union ProfileSaveResult(ProfileStored, ProfileChanged, OrganizationChanged);

public interface ISettingsService
{
    Task<UiSettingsEntity?> GetUiSettingsAsync(string profile, CancellationToken cancellationToken = default);
    Task SaveUiSettingsAsync(string profile, object data, CancellationToken cancellationToken = default);
    Task<ProfileSaveResult> SaveProfileAsync(Guid tenant, string profile, ProfileRevision? expected,
        object fields, IReadOnlyDictionary<string, object> providerFields, CancellationToken cancellationToken = default);
    Task<EmbeddingPreferences> GetEmbeddingPreferencesAsync(string profile = "default", CancellationToken cancellationToken = default);
    
    // Nowe metody dla dostępu do pojedynczych ustawień
    Task<string?> GetSettingAsync(string settingName, string profile = "default", CancellationToken cancellationToken = default);
    Task SetSettingAsync(string settingName, string? value, string profile = "default", CancellationToken cancellationToken = default);
    Task<Dictionary<string, object>> GetAllSettingsAsync(string profile = "default", CancellationToken cancellationToken = default);
}

public sealed class EmbeddingPreferences
{
    public string Provider { get; set; } = "Local"; // Local, OpenAI, AzureOpenAI, GoogleGemini, Ollama
    public string? Model { get; set; } // np. text-embedding-3-small, gemini-embedding-001, itp.
}


