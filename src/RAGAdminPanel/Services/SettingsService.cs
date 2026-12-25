using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using RAGAdminPanel.Data;
using RAGAdminPanel.Data.Entities;

namespace RAGAdminPanel.Services;

public class SettingsService : ISettingsService
{
    private readonly IDbContextFactory<RAGDbContext> _dbFactory;
    private readonly ITenantProvider _tenantProvider;
    private readonly IHubContext<SettingsHub> _settingsHub;
    private readonly PanelEvents? _panel;

    public SettingsService(IDbContextFactory<RAGDbContext> dbFactory, ITenantProvider tenantProvider, IHubContext<SettingsHub> settingsHub, PanelEvents? panel = null)
    {
        _dbFactory = dbFactory;
        _tenantProvider = tenantProvider;
        _settingsHub = settingsHub;
        _panel = panel;
    }

    public async Task<UiSettingsEntity?> GetUiSettingsAsync(string profile, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        return await db.UiSettings.AsNoTracking()
            .OrderByDescending(s => s.UpdatedAt)
            .FirstOrDefaultAsync(s => s.Profile == profile, cancellationToken);
    }

    public async Task SaveUiSettingsAsync(string profile, object data, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var json = data is string s ? s : JsonSerializer.Serialize(data);
        var existing = await db.UiSettings
            .FirstOrDefaultAsync(x => x.Profile == profile, cancellationToken);
        if (existing is null)
        {
            var entity = new UiSettingsEntity
            {
                TenantId = db.TenantId,
                Profile = profile,
                Data = json,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            db.UiSettings.Add(entity);
        }
        else
        {
            existing.Data = json;
            existing.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(cancellationToken);

        if (_panel is not null) await _panel.PublishAsync(db.TenantId, new SettingsSaved());

        // SignalR remains available to other clients.
        try
        {
            await _settingsHub.Clients.Group($"ten:{db.TenantId}")
                .SendCoreAsync("SettingsUpdated", new object?[] { new { Profile = profile, UpdatedAt = DateTime.UtcNow } }, cancellationToken);
        }
        catch { }
    }

    public async Task<EmbeddingPreferences> GetEmbeddingPreferencesAsync(string profile = "default", CancellationToken cancellationToken = default)
    {
        var prefs = new EmbeddingPreferences();
        try
        {
            var ui = await GetUiSettingsAsync(profile, cancellationToken);
            if (ui is null || string.IsNullOrWhiteSpace(ui.Data)) return prefs;

            using var doc = JsonDocument.Parse(ui.Data);
            var root = doc.RootElement;

            if (root.TryGetProperty("EmbeddingProvider", out var provEl) && provEl.ValueKind == JsonValueKind.String)
            {
                prefs.Provider = provEl.GetString() ?? prefs.Provider;
            }

            // Model per provider
            if (prefs.Provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase))
            {
                if (root.TryGetProperty("OpenAIEmbeddingModel", out var m) && m.ValueKind == JsonValueKind.String)
                    prefs.Model = m.GetString();
            }
            else if (prefs.Provider.Equals("GoogleGemini", StringComparison.OrdinalIgnoreCase))
            {
                if (root.TryGetProperty("GeminiEmbeddingModel", out var m) && m.ValueKind == JsonValueKind.String)
                    prefs.Model = m.GetString();
            }
            else if (prefs.Provider.Equals("Ollama", StringComparison.OrdinalIgnoreCase))
            {
                if (root.TryGetProperty("OllamaEmbeddingModel", out var m) && m.ValueKind == JsonValueKind.String)
                    prefs.Model = m.GetString();
            }
            else if (prefs.Provider.Equals("AzureOpenAI", StringComparison.OrdinalIgnoreCase))
            {
                // brak pola modelu w UI — używamy deploymentu z konfiguracji jeśli kiedyś dodamy
                prefs.Model = null;
            }
        }
        catch
        {
            // Ignoruj błędy i zwróć domyślne preferencje
        }
        return prefs;
    }

    public async Task<string?> GetSettingAsync(string settingName, string profile = "default", CancellationToken cancellationToken = default)
    {
        try
        {
            var ui = await GetUiSettingsAsync(profile, cancellationToken);
            if (ui is null || string.IsNullOrWhiteSpace(ui.Data)) 
                return null;

            using var doc = JsonDocument.Parse(ui.Data);
            var root = doc.RootElement;

            if (root.TryGetProperty(settingName, out var element))
            {
                return element.ValueKind switch
                {
                    JsonValueKind.String => element.GetString(),
                    JsonValueKind.Number => element.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => element.GetRawText()
                };
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    public async Task SetSettingAsync(string settingName, string? value, string profile = "default", CancellationToken cancellationToken = default)
    {
        var settings = await GetAllSettingsAsync(profile, cancellationToken);
        
        if (value == null)
        {
            settings.Remove(settingName);
        }
        else
        {
            settings[settingName] = value;
        }

        await SaveUiSettingsAsync(profile, settings, cancellationToken);
    }

    public async Task<Dictionary<string, object>> GetAllSettingsAsync(string profile = "default", CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, object>();
        
        try
        {
            var ui = await GetUiSettingsAsync(profile, cancellationToken);
            if (ui is null || string.IsNullOrWhiteSpace(ui.Data)) 
                return result;

            using var doc = JsonDocument.Parse(ui.Data);
            var root = doc.RootElement;

            foreach (var property in root.EnumerateObject())
            {
                result[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? "",
                    JsonValueKind.Number => property.Value.GetRawText(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Array or JsonValueKind.Object => property.Value.GetRawText(),
                    _ => property.Value.GetRawText()
                };
            }
        }
        catch
        {
            // Return empty dictionary on error
        }

        return result;
    }
}


