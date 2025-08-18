using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public class ApiKeyExceptionTests
{
    [Fact]
    public void ApiKeyException_Contains_Display_Info_And_Link()
    {
        var ex = new ApiKeyException("openai", "embeddings");
        Assert.Contains("OpenAI", ex.Message);
        Assert.Contains("/settings#openai", ex.Message);
        Assert.Equal("openai", ex.ProviderName);
        Assert.Equal("/settings#openai", ex.SettingsUrl);
        Assert.False(string.IsNullOrWhiteSpace(ex.ConfigurationHelp));
    }
}


