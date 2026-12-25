namespace RAGAdminPanel.Services;

internal static class OrganizationServices
{
    extension(IServiceScopeFactory scopes)
    {
        // A circuit may select a new organization while a long operation is
        // awaiting file IO. Keep the entire write in its original scope.
        public AsyncServiceScope ForOrganization(Guid id)
        {
            var scope = scopes.CreateAsyncScope();
            try
            {
                scope.ServiceProvider.GetRequiredService<ITenantProvider>().TenantId = id;
                return scope;
            }
            catch
            {
                scope.Dispose();
                throw;
            }
        }
    }
}
