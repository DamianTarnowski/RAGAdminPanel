using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using RAGAdminPanel.Configuration;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public class ConfigurationManagerTests
{
    private static ConfigurationManager CreateManager(
        RAGConfiguration? cfg = null,
        Dictionary<string, string?>? ui = null)
    {
        var rag = cfg ?? new RAGConfiguration
        {
            EmbeddingProvider = "OpenAI",
            OpenAI = new OpenAIConfig
            {
                ApiKey = string.Empty,
                BaseUrl = "https://api.openai.com/v1",
                ChatModel = "gpt-4o",
                EmbeddingModel = "text-embedding-3-small",
                EmbeddingDimensions = 1536
            }
        };

        var options = Options.Create(rag);
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetSettingAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string name, string profile, CancellationToken _) =>
            {
                if (ui != null && ui.TryGetValue(name, out var v)) return v;
                return null;
            });

        return new ConfigurationManager(options, settings.Object, Mock.Of<ILogger<ConfigurationManager>>());
    }

    [Fact]
    public async Task GetProviderConfigAsync_Uses_UI_Overrides_For_OpenAI()
    {
        // Arrange
        var overrides = new Dictionary<string, string?>
        {
            ["OpenAIApiKey"] = "sk-test",
            ["OpenAIChatModel"] = "gpt-4o-mini",
            ["OpenAIEmbeddingModel"] = "text-embedding-3-large"
        };
        var mgr = CreateManager(ui: overrides);

        // Act
        var cfg = await mgr.GetProviderConfigAsync("openai");

        // Assert
        Assert.Equal("OpenAI", cfg.ProviderName);
        Assert.Equal("sk-test", cfg.ApiKey);
        Assert.Equal("gpt-4o-mini", cfg.ChatModel);
        Assert.Equal("text-embedding-3-large", cfg.EmbeddingModel);
        Assert.Equal("https://api.openai.com/v1", cfg.BaseUrl);
    }

    [Fact]
    public async Task GetValidatedProviderConfigAsync_Throws_For_Missing_OpenAI_Key()
    {
        // Arrange: brak klucza, domyślny BaseUrl istnieje → spodziewamy się ProviderConfigurationException (brak klucza)
        var mgr = CreateManager();

        // Act + Assert
        await Assert.ThrowsAsync<ProviderConfigurationException>(() =>
            mgr.GetValidatedProviderConfigAsync("openai", operation: "test"));
    }

    [Fact]
    public async Task GetProviderConfigAsync_Normalizes_Synonyms()
    {
        var mgr = CreateManager(new RAGConfiguration
        {
            GoogleGemini = new GoogleGeminiConfig { ApiKey = "k" },
            AzureOpenAI = new AzureOpenAIConfig { Endpoint = "https://x/", ApiKey = "k" }
        });

        var gemini = await mgr.GetProviderConfigAsync("gemini");
        var azure = await mgr.GetProviderConfigAsync("azure");

        Assert.Equal("GoogleGemini", gemini.ProviderName);
        Assert.Equal("AzureOpenAI", azure.ProviderName);
    }
}


