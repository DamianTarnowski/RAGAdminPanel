using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Moq;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

public class ApiKeyNotificationServiceTests
{
    [Fact]
    public async Task NotifyMissingApiKeyAsync_Sends_SignalR_Message_To_Tenant_Group()
    {
        // Arrange
        var cfgMgr = new Mock<IConfigurationManager>();
        var tenant = new Mock<ITenantProvider>();
        tenant.SetupProperty(t => t.TenantId, TenantProvider.DefaultTenant);

        var clientProxy = new Mock<IClientProxy>();
        clientProxy.Setup(c => c.SendCoreAsync(
            It.Is<string>(m => m == "ApiKeyNotification"),
            It.IsAny<object?[]>(),
            It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var mockClients = new Mock<IHubClients>();
        mockClients.Setup(c => c.Group(It.IsAny<string>())).Returns(clientProxy.Object);

        var hub = new Mock<IHubContext<SettingsHub>>();
        hub.Setup(h => h.Clients).Returns(mockClients.Object);

        var service = new ApiKeyNotificationService(
            cfgMgr.Object,
            hub.Object,
            tenant.Object,
            Mock.Of<ILogger<ApiKeyNotificationService>>());

        // Act
        await service.NotifyMissingApiKeyAsync("openai", "test-op");

        // Assert
        mockClients.Verify(c => c.Group($"ten:{TenantProvider.DefaultTenant}"), Times.AtLeastOnce);
        clientProxy.Verify(c => c.SendCoreAsync(
            "ApiKeyNotification",
            It.Is<object?[]>(args =>
                args != null && args.Length == 1 &&
                args[0] != null && args[0].GetType() == typeof(ApiKeyNotification) &&
                ((ApiKeyNotification)args[0]!).ProviderName == "openai"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetMissingApiKeysAsync_Reports_Misconfigured_Providers()
    {
        // Arrange: provider bez klucza powinien być raportowany
        var cfgMgr = new Mock<IConfigurationManager>();
        cfgMgr.Setup(m => m.GetProviderConfigAsync("openai", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProviderConfiguration
            {
                ProviderName = "OpenAI",
                ApiKey = string.Empty,
                BaseUrl = "https://api.openai.com/v1",
                ChatModel = "gpt-4o",
                EmbeddingModel = "text-embedding-3-small"
            });

        var tenant = new Mock<ITenantProvider>();
        tenant.SetupProperty(t => t.TenantId, TenantProvider.DefaultTenant);

        var hub = new Mock<IHubContext<SettingsHub>>();
        hub.Setup(h => h.Clients).Returns(Mock.Of<IHubClients>());

        var service = new ApiKeyNotificationService(
            cfgMgr.Object,
            hub.Object,
            tenant.Object,
            Mock.Of<ILogger<ApiKeyNotificationService>>());

        // Act
        var list = await service.GetMissingApiKeysAsync();

        // Assert: oczekujemy, że OpenAI pojawi się jako brakujący (brak klucza)
        Assert.Contains(list, i => i.ProviderName == "openai");
    }
}


