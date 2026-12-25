using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;
using RAGAdminPanel.Data;

namespace RAGAdminPanel.Services
{
    public static class DbContextFactoryExtensions
    {
        public static async Task<RAGDbContext> CreateTenantDbContextAsync(
            this IDbContextFactory<RAGDbContext> factory,
            ITenantProvider tenantProvider,
            CancellationToken cancellationToken = default)
        {
            var tenantId = tenantProvider.TenantId;
            var ctx = await factory.CreateDbContextAsync(cancellationToken);
            ctx.TenantId = tenantId;
            return ctx;
        }

        public static RAGDbContext CreateTenantDbContext(
            this IDbContextFactory<RAGDbContext> factory,
            ITenantProvider tenantProvider)
        {
            var ctx = factory.CreateDbContext();
            ctx.TenantId = tenantProvider.TenantId;
            return ctx;
        }
    }
}



