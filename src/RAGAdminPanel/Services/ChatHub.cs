using Microsoft.AspNetCore.SignalR;
using System.Runtime.CompilerServices;

namespace RAGAdminPanel.Services;

public class ChatHub : Hub
{
    private readonly ITenantProvider _tenantProvider;
    private readonly IRAGService _ragService;

    public ChatHub(ITenantProvider tenantProvider, IRAGService ragService)
    {
        _tenantProvider = tenantProvider;
        _ragService = ragService;
    }

    public async Task JoinBot(Guid tenantId, Guid botId)
    {
        _tenantProvider.TenantId = tenantId;
        await Groups.AddToGroupAsync(Context.ConnectionId, $"ten:{tenantId}:bot:{botId}");
    }

    public async IAsyncEnumerable<string> SendMessage(Guid tenantId, Guid botId, string conversationId, string message, Dictionary<string, object>? metadata = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        _tenantProvider.TenantId = tenantId;
        var options = new RAGOptions
        {
            Mode = RAGMode.Conversational,
            LLMOptions = new LLMGenerationOptions { UseStreaming = true, Language = "pl" }
        };
        if (metadata != null)
        {
            foreach (var kv in metadata)
                options.QueryMetadata[kv.Key] = kv.Value;
        }
        options.QueryMetadata["botId"] = botId.ToString();

        var history = new List<ConversationMessage>();
        await foreach (var chunk in _ragService.QueryWithConversationStreamAsync(message, history, options, cancellationToken))
        {
            yield return chunk;
        }
    }
}


