using Microsoft.Extensions.Logging.Abstractions;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public sealed class PanelEventsTests
{
    [Fact]
    public async Task ReplacingAViewLeavesOnlyTheCurrentSubscription()
    {
        var tenant = Guid.NewGuid();
        var other = Guid.NewGuid();
        var events = new PanelEvents(NullLogger<PanelEvents>.Instance);
        List<string> received = [];
        Task RecordAsync(string value) { received.Add(value); return Task.CompletedTask; }
        using var first = events.Listen(tenant, _ => RecordAsync("first"));
        using var second = events.Listen(other, _ => RecordAsync("second"));
        await events.PublishAsync(tenant, new SettingsSaved());
        first.Dispose();
        first.Dispose();
        await events.PublishAsync(tenant, new SettingsSaved());
        await events.PublishAsync(other, new SettingsSaved());
        Assert.Equal(["first", "second"], received);
    }

    [Fact]
    public async Task OneUnavailableRecipientDoesNotBreakOtherViews()
    {
        var tenant = Guid.NewGuid();
        var events = new PanelEvents(NullLogger<PanelEvents>.Instance);
        using var gone = events.Listen(tenant, _ => Task.FromException(new ObjectDisposedException("view")));
        int count = 0;
        using var ready = events.Listen(tenant, message =>
        {
            if (message is SettingsSaved) count++;
            return Task.CompletedTask;
        });
        await events.PublishAsync(tenant, new SettingsSaved());
        Assert.Equal(1, count);
    }
}
