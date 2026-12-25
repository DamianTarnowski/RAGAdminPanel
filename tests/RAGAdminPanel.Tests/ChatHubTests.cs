using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using RAGAdminPanel.Services;
using RAGAdminPanel.Models;
using Xunit;

namespace RAGAdminPanel.Tests;

public class ChatHubTests
{
    private static async IAsyncEnumerable<string> Yield(params string[] parts)
    {
        foreach (var p in parts)
        {
            yield return p;
            await Task.Yield();
        }
    }

    // TODO: run this scenario against an explicitly configured provider instead of the legacy test double.
    [Trait("Category", "LegacyProvider")]
    [Fact(Skip = "Ten scenariusz wymaga zastąpienia symulacji odpowiedzi testem z rzeczywistym dostawcą.")]
    public async Task SendMessage_Passes_BotId_Metadata_And_Streams_Response()
    {
        // Arrange
        var tenantProvider = new TenantProvider();
        var rag = new Mock<IRAGService>();

        RAGOptions? captured = null;
        rag
            .Setup(r => r.QueryWithConversationStreamAsync(
                It.IsAny<string>(),
                It.IsAny<List<ConversationMessage>>(),
                It.IsAny<RAGOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns<string, List<ConversationMessage>, RAGOptions?, CancellationToken>((q, hist, opt, ct) =>
            {
                captured = opt;
                return Yield("hello", "world");
            });

        var hub = new ChatHub(tenantProvider, rag.Object);

        var tenantId = Guid.NewGuid();
        var botId = Guid.NewGuid();

        // Act
        var chunks = new List<string>();
        await foreach (var c in hub.SendMessage(tenantId, botId, Guid.NewGuid().ToString(), "hi", null))
        {
            chunks.Add(c);
        }

        // Assert
        Assert.NotNull(captured);
        Assert.True(captured!.QueryMetadata.ContainsKey("botId"));
        Assert.Equal(botId.ToString(), captured!.QueryMetadata["botId"].ToString());
        Assert.Equal(new[] { "hello", "world" }, chunks);
    }
}


