using Microsoft.EntityFrameworkCore;

namespace RAGAdminPanel.Data;

internal sealed record HnswBuild(int Neighbors, int Candidates);
internal sealed record HnswRefusal(string Reason);
internal union HnswDecision(HnswBuild, HnswRefusal);

internal static class HnswIndex
{
    internal static HnswDecision Plan(int m, int efConstruction)
    {
        if (m is < 2 or > 100)
            return new HnswRefusal("Wybierz wartość m od 2 do 100.");
        if (efConstruction > 1000 || efConstruction < 2 * m)
            return new HnswRefusal($"Dla m = {m} wybierz ef_construction od {2 * m} do 1000.");
        return new HnswBuild(m, efConstruction);
    }

    // Utility statements take integer literals for index storage parameters.
    // The names are fixed and neither identifier comes from form input.
    private static string CreateSql(HnswBuild build, bool replacement)
    {
        var index = replacement
            ? "idx_document_embeddings_vector_replacement"
            : "IF NOT EXISTS idx_document_embeddings_vector";
        return FormattableString.Invariant($"""
            CREATE INDEX {index} ON document_embeddings USING hnsw (embedding vector_cosine_ops)
            WITH (m = {build.Neighbors}, ef_construction = {build.Candidates})
            """);
    }

    internal static Task EnsureAsync(RAGDbContext db, HnswBuild build, CancellationToken ct = default) =>
        ApplyAsync(db, build, replacement: false, ct);

    internal static Task RebuildAsync(RAGDbContext db, HnswBuild build, CancellationToken ct = default) =>
        ApplyAsync(db, build, replacement: true, ct);

    private static async Task ApplyAsync(RAGDbContext db, HnswBuild build, bool replacement, CancellationToken ct)
    {
        // A DDL commit with a lost acknowledgement must not cause another
        // full rebuild. The context owns the connection, this operation owns
        // the transaction and issues each command once, outside the EF retry loop.
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var connection = db.Database.GetDbConnection();
            await using var transaction = await connection.BeginTransactionAsync(ct);

            async Task Execute(string sql)
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandTimeout = 300;
                command.CommandText = sql;
                await command.ExecuteNonQueryAsync(ct);
            }

            await Execute("SET LOCAL lock_timeout = '3s'");
            await Execute("SELECT pg_advisory_xact_lock(hashtext('RAGAdminPanel'), hashtext('hnsw'))");
            if (replacement)
            {
                // Refuse a busy table before starting expensive work. Never
                // escalate a weaker table lock while a reader waits to write.
                await Execute("LOCK TABLE document_embeddings IN ACCESS EXCLUSIVE MODE NOWAIT");
            }
            await Execute(CreateSql(build, replacement));
            if (replacement)
            {
                await Execute("DROP INDEX IF EXISTS idx_document_embeddings_vector");
                await Execute("ALTER INDEX idx_document_embeddings_vector_replacement RENAME TO idx_document_embeddings_vector");
            }
            await transaction.CommitAsync(ct);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
