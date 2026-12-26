using System.Text.Json;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class SettingsProfileJsonTests
{
    [Fact]
    public void One_update_preserves_unknown_sections_and_applies_the_selected_provider_last()
    {
        const string previous = """
            {
              "ExtraSection": { "Level": 9, "History": ["first", "second"] },
              "SemanticWeight": 0.7,
              "OldToggle": false
            }
            """;
        var next = SettingsProfileJson.Merge(previous,
            new { SemanticWeight = 0.65, EmbeddingProvider = "Local", RrfK = 42 },
            new { EmbeddingProvider = "Ollama", OllamaEmbeddingModel = "example" });

        Assert.Equal(0.65, next["SemanticWeight"].GetDouble());
        Assert.Equal(42, next["RrfK"].GetInt32());
        Assert.Equal("Ollama", next["EmbeddingProvider"].GetString());
        Assert.Equal("example", next["OllamaEmbeddingModel"].GetString());
        Assert.False(next["OldToggle"].GetBoolean());
        Assert.Equal(9, next["ExtraSection"].GetProperty("Level").GetInt32());
        Assert.Equal("second", next["ExtraSection"].GetProperty("History")[1].GetString());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[1, 2]")]
    [InlineData("{")]
    public void Unreadable_existing_data_must_not_be_replaced_with_defaults(string content) =>
        Assert.Throws<JsonException>(() => SettingsProfileJson.Merge(content, new { RrfK = 60 }));

    [Fact]
    public void New_profile_values_round_trip_without_turning_numbers_into_strings()
    {
        var first = SettingsProfileJson.Merge(null, new { VerboseLogging = false, SemanticWeight = 0.45 });
        var result = SettingsProfileJson.Merge(JsonSerializer.Serialize(first), new { VerboseLogging = true });
        Assert.True(result["VerboseLogging"].GetBoolean());
        Assert.Equal(0.45, result["SemanticWeight"].GetDouble());
    }
}
