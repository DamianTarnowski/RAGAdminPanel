using System.Text.Json;

namespace RAGAdminPanel.Services;

/// <summary>Apply a form and its provider-specific fields without replacing unrelated preferences.</summary>
internal static class SettingsProfileJson
{
    internal static Dictionary<string, JsonElement> Merge(string? current, params ReadOnlySpan<object> updates)
    {
        Dictionary<string, JsonElement> result = string.IsNullOrWhiteSpace(current)
            ? []
            : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(current)
              ?? throw new JsonException("The preferences must be a JSON object.");

        foreach (var update in updates)
        {
            foreach (var field in JsonSerializer.SerializeToElement(update).EnumerateObject())
                result[field.Name] = field.Value;
        }

        return result;
    }
}
