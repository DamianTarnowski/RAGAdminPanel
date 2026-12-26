using Microsoft.EntityFrameworkCore;
using RAGAdminPanel.Configuration;
using RAGAdminPanel.Services;

namespace RAGAdminPanel.Data;

internal static class PanelDatabase
{
    // Use the pre-provisioned database selected by the operator.
    internal static async Task<string?> PrepareAsync(IServiceProvider services, PostgreSQLConfig postgres, ILogger logger)
    {
        await using var scope = services.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<RAGDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        db.TenantId = TenantProvider.DefaultTenant;
        try
        {
            if (!await db.Database.CanConnectAsync())
            {
                return "Nie udało się połączyć z PostgreSQL. Sprawdź RAG__PostgreSQL__ConnectionString.";
            }
            // Migrations can install the extension when the operator role is allowed to.
            // If that fails, report the missing prerequisite rather than hiding the error.
            try
            {
                await db.Database.MigrateAsync();
            }
            catch (Npgsql.PostgresException)
            {
                if (!await db.IsPgVectorAvailableAsync())
                    return "Przed migracją przygotuj rozszerzenie vector w wybranej bazie. Zobacz docs/START.md.";
                throw;
            }
            if (!await db.IsPgVectorAvailableAsync())
            {
                return "W wybranej bazie brakuje rozszerzenia vector. Zobacz docs/START.md.";
            }

            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO tenants (id, name, created_at)
                SELECT {TenantProvider.DefaultTenant}, 'Default', NOW()
                WHERE NOT EXISTS (SELECT 1 FROM tenants)
                ON CONFLICT (id) DO NOTHING
                """);
        }
        catch (Exception ex)
        {
            return $"Nie udało się przygotować schematu PostgreSQL ({ex.GetType().Name}). " +
                "Sprawdź migracje, uprawnienia oraz rozszerzenia vector i uuid-ossp. Zobacz docs/START.md.";
        }

        switch (HnswIndex.Plan(postgres.HnswM, postgres.HnswEfConstruction))
        {
            case HnswRefusal invalid:
                logger.LogWarning("Pominięto tworzenie indeksu HNSW. {Reason}", invalid.Reason);
                break;
            case HnswBuild build:
                try
                {
                    await HnswIndex.EnsureAsync(db, build);
                }
                catch (Exception ex)
                {
                    logger.LogWarning("Sprawdź indeks HNSW w diagnostyce panelu. {ErrorType}", ex.GetType().Name);
                }
                break;
        }
        return null;
    }
}
