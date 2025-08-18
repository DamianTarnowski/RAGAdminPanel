using Microsoft.EntityFrameworkCore;
using RAGAdminPanel.Data;
using RAGAdminPanel.Data.Entities;

namespace RAGAdminPanel.Services;

public class ChatConversationService : IChatConversationService
{
    private readonly IDbContextFactory<RAGDbContext> _dbFactory;
    private readonly ITenantProvider _tenantProvider;

    public ChatConversationService(IDbContextFactory<RAGDbContext> dbFactory, ITenantProvider tenantProvider)
    {
        _dbFactory = dbFactory;
        _tenantProvider = tenantProvider;
    }

    public async Task<List<ChatConversationEntity>> GetConversationsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        return await db.ChatConversations
            .AsNoTracking()
            .OrderByDescending(c => c.UpdatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<ChatConversationEntity> CreateConversationAsync(string? title = null, CancellationToken cancellationToken = default)
    {
        var entity = new ChatConversationEntity
        {
            TenantId = _tenantProvider.TenantId,
            Title = string.IsNullOrWhiteSpace(title) ? "Nowa konwersacja" : title!,
            MessagesJson = "[]",
            UpdatedAt = DateTime.UtcNow
        };
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        db.ChatConversations.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return entity;
    }

    public async Task UpdateConversationAsync(Guid id, string title, string messagesJson, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var entity = await db.ChatConversations.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null) return;
        entity.Title = title;
        entity.MessagesJson = messagesJson;
        entity.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteConversationAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateTenantDbContextAsync(_tenantProvider, cancellationToken);
        var entity = await db.ChatConversations.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null) return;
        db.ChatConversations.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);
    }
}


