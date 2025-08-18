using RAGAdminPanel.Data.Entities;
using RAGAdminPanel.Services;

namespace RAGAdminPanel.Services;

public interface IChatConversationService
{
    Task<List<ChatConversationEntity>> GetConversationsAsync(CancellationToken cancellationToken = default);
    Task<ChatConversationEntity> CreateConversationAsync(string? title = null, CancellationToken cancellationToken = default);
    Task UpdateConversationAsync(Guid id, string title, string messagesJson, CancellationToken cancellationToken = default);
    Task DeleteConversationAsync(Guid id, CancellationToken cancellationToken = default);
}


