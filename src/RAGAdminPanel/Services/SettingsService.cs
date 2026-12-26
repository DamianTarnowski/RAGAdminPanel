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
            .OrderByDescending(s => s.UpdatedAt).ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync(s => s.Profile == profile, cancellationToken);
    }

    public async Task SaveUiSettingsAsync(string profile, object data, CancellationToken cancellationToken = default)
    {
        var json = data is string text ? text : JsonSerializer.Serialize(data);
        await WriteAsync(_tenantProvider.TenantId, profile, _ => json, cancellationToken);
    }

    public Task<ProfileSaveResult> SaveProfileAsync(Guid tenant, string profile, ProfileRevision? expected,
        object fields, IReadOnlyDictionary<string, object> providerFields, CancellationToken cancellationToken = default)
    {
        if (_tenantProvider.TenantId != tenant)
            return Task.FromResult<ProfileSaveResult>(new OrganizationChanged());

        return WriteAsync(tenant, profile, row =>
        {
            if (ProfileRevision.From(row) != expected) return null;
            var merged = SettingsProfileJson.Merge(row?.Data, fields, providerFields);
            return JsonSerializer.Serialize(merged);
        }, cancellationToken, requireCurrentTenant: true);
    }

    // The caller captures the organization before its first await. A pooled
    // context always gets that same organization, including on an EF retry.
    private async Task<ProfileSaveResult> WriteAsync(Guid tenant, string profile,
        Func<UiSettingsEntity?, string?> prepare, CancellationToken ct, bool requireCurrentTenant = false)
    {
        await using var coordinator = await _dbFactory.CreateDbContextAsync(ct);
        var strategy = coordinator.Database.CreateExecutionStrategy();
        (string TransactionId, ProfileRevision Revision)? submitted = null;
        var result = await strategy.ExecuteAsync(WriteAttemptAsync, ct);
        if (result is ProfileStored saved)
            await NotifyAsync(tenant, profile, saved.Revision.UpdatedAt);
        return result;

        async Task<ProfileSaveResult> WriteAttemptAsync(CancellationToken cancellation)
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellation);
            db.TenantId = tenant;
            await using var transaction = db.Database.IsNpgsql()
                ? await db.Database.BeginTransactionAsync(cancellation)
                : null;
            string? transactionId = null;
            if (transaction is not null)
            {
                // Lock even when no profile row exists yet. The transaction ID
                // identifies this write independently of the profile timestamp.
                transactionId = await db.Database.SqlQuery<string>($"""
                    SELECT pg_current_xact_id()::text AS "Value"
                    FROM pg_advisory_xact_lock(hashtext({tenant.ToString()}), hashtext({profile}))
                    """).SingleAsync(cancellation);

                if (submitted is { } prior)
                {
                    // A client may have lost the acknowledgement of a successful
                    // commit. A newer writer may already have changed the row.
                    var status = await db.Database.SqlQuery<string>($"""
                        SELECT coalesce(pg_xact_status(CAST({prior.TransactionId} AS xid8)), 'unknown') AS "Value"
                        """).SingleAsync(cancellation);
                    if (status == "committed") return new ProfileStored(prior.Revision);
                    if (status != "aborted")
                        throw new InvalidOperationException("The previous database commit could not be verified.");
                    submitted = null;
                }
            }

            if (requireCurrentTenant && _tenantProvider.TenantId != tenant) return new OrganizationChanged();

            var row = await db.UiSettings
                .OrderByDescending(entry => entry.UpdatedAt).ThenByDescending(entry => entry.Id)
                .FirstOrDefaultAsync(entry => entry.Profile == profile, cancellation);
            var json = prepare(row);
            if (json is null) return new ProfileChanged();

            // PostgreSQL round-trips timestamps at microsecond precision.
            var now = DateTime.UtcNow;
            now = now.AddTicks(-(now.Ticks % 10));
            if (row is null)
            {
                row = new UiSettingsEntity { Id = Guid.NewGuid(), TenantId = tenant, Profile = profile, CreatedAt = now };
                db.UiSettings.Add(row);
            }
            else if (now <= row.UpdatedAt)
            {
                now = row.UpdatedAt.AddTicks(10);
            }

            row.Data = json;
            row.UpdatedAt = now;
            var revision = new ProfileRevision(row.Id, now);
            await db.SaveChangesAsync(cancellation);
            if (transaction is not null && transactionId is not null)
            {
                submitted = (transactionId, revision);
                await transaction.CommitAsync(cancellation);
            }
            return new ProfileStored(revision);
        }
    }

    private async Task NotifyAsync(Guid tenant, string profile, DateTime updatedAt)
    {
        if (_panel is not null) await _panel.PublishAsync(tenant, new SettingsSaved());
        try
        {
            await _settingsHub.Clients.Group($"ten:{tenant}")
                .SendCoreAsync("SettingsUpdated", [new { Profile = profile, UpdatedAt = updatedAt }]);
        }
        catch
        {
            // The commit is durable even if a SignalR client has disconnected.
        }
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
        await WriteAsync(_tenantProvider.TenantId, profile, row =>
        {
            var fields = SettingsProfileJson.Merge(row?.Data);
            if (value is null) fields.Remove(settingName);
            else fields[settingName] = JsonSerializer.SerializeToElement(value);
            return JsonSerializer.Serialize(fields);
        }, cancellationToken);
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


