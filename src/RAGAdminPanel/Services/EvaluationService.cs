using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RAGAdminPanel.Data;
using RAGAdminPanel.Data.Entities;

namespace RAGAdminPanel.Services;

/// <summary>Measure retrieval against document ids. No generated answers, judge calls or synthetic scores.</summary>
public sealed class EvaluationService(
    IDbContextFactory<RAGDbContext> factory,
    ILogger<EvaluationService> logger,
    ITenantProvider tenant,
    IServiceScopeFactory scopes) : IEvaluationService
{
    public Task<EvaluationRunEntity> StartEvaluationAsync(
        int datasetSize = 200, string profile = "default", Guid? botId = null, RAGOptions? ragOptions = null,
        CancellationToken cancellationToken = default) =>
        MeasureAsync(new TitleProbe(datasetSize), profile, botId, ragOptions, null, cancellationToken);

    public async Task<EvaluationRunEntity> MeasureAsync(
        EvaluationInput input, string profile, Guid? botId, RAGOptions? ragOptions,
        IProgress<(int Completed, int Total)>? progress, CancellationToken ct)
    {
        var tenantId = tenant.TenantId;
        await using var scope = scopes.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var owner = provider.GetRequiredService<ITenantProvider>();
        owner.TenantId = tenantId;
        await using var db = await factory.CreateTenantDbContextAsync(owner, CancellationToken.None);
        var store = provider.GetRequiredService<IVectorStoreService>();
        var local = ragOptions?.UseHybridSearch == true ? provider.GetRequiredService<LocalEmbeddingService>() : null;
        var requested = ragOptions?.SearchOptions ?? new();
        var options = new SearchOptions
        {
            BotId = botId, MaxResults = 10, IncludeContext = false, RewriteQuery = false, UseReranking = false,
            FusionStrategy = requested.FusionStrategy, RrfK = Math.Max(1, requested.RrfK),
            SemanticWeight = double.IsFinite(requested.SemanticWeight) ? Math.Clamp(requested.SemanticWeight, 0, 1) : 0.7,
            SimilarityThreshold = 0
        };
        var vectorOptions = options.ForHybridRanking();
        if (local?.GetProviderInfo() is { } info)
            vectorOptions.EmbeddingModel = $"{info.ModelName}/{info.Dimensions}";
        var source = input is TitleProbe ? "titles" : "labels";
        var run = new EvaluationRunEntity
        {
            Id = Guid.NewGuid(), TenantId = tenantId, BotId = botId, Status = "Running",
            Profile = string.IsNullOrWhiteSpace(profile) ? "default" : profile.Trim(),
            StartedAt = DateTime.UtcNow, DatasetSize = 0,
            // Only persist the retrieval recipe. Request metadata can contain private settings.
            RagConfigJson = JsonSerializer.Serialize(new
            {
                protocol = RetrievalReport.Current, source,
                model = vectorOptions.EmbeddingModel,
                mode = local is null ? "fulltext" : options.FusionStrategy.ToString(),
                options.SemanticWeight, options.RrfK
            }, JsonSerializerOptions.Web)
        };
        if (run.Profile.Length > 100)
        {
            run.Status = "Rejected";
            run.Notes = "Nazwa profilu może mieć najwyżej 100 znaków.";
            run.FinishedAt = DateTime.UtcNow;
            return run;
        }

        // The user can cancel this awaited operation. It never keeps running
        // in a captured Blazor scope or launches a detached Python process.
        // Commit one terminal record. A cancelled request or a dead host
        // cannot leave an intermediate Running state in the database.
        try
        {
            ct.ThrowIfCancellationRequested();
            var selection = await SelectQuestionsAsync(db, input, botId, ct);
            if (selection is InvalidQuestion problem)
            {
                run.Status = "Rejected";
                run.Notes = problem.Message;
            }
            else if (selection is QuestionSet batch)
            {
                run.DatasetSize = batch.Questions.Count;
                progress?.Report((0, run.DatasetSize));
                int vectorMatches = 0;
                List<RankedCase> observations = new(run.DatasetSize);
                foreach (var question in batch.Questions)
                {
                    ct.ThrowIfCancellationRequested();
                    var documents = await store.SearchDocumentsAsync(question.Query, options, ct);
                    Guid[] retrieved;
                    if (local is null)
                    {
                        retrieved = [.. documents.Select(doc => doc.Id)];
                    }
                    else
                    {
                        var vector = await local.GenerateEmbeddingAsync(question.Query, ct);
                        if (!vector.HasValue) throw new InvalidOperationException("Brak lokalnego wektora zapytania.");
                        var hits = await store.SearchByOptionsAsync(vector.Value.ToArray(), vectorOptions, null, ct);
                        if (hits.Count > 0) vectorMatches++;
                        var combined = HybridRanking.Combine(hits.Select(SearchResultItem.FromVector),
                            documents, options, question.Query, run.StartedAt);
                        retrieved = [.. combined.Select(item => item.DocumentId)];
                    }
                    observations.Add(new(question.Expected, retrieved));
                    if (observations.Count % 5 == 0 || observations.Count == run.DatasetSize)
                        progress?.Report((observations.Count, run.DatasetSize));
                }

                ct.ThrowIfCancellationRequested();
                var report = RetrievalReport.Score(source, observations) with
                {
                    WithVectorCandidates = local is null ? null : vectorMatches
                };
                run.MetricsJson = JsonSerializer.Serialize(report, JsonSerializerOptions.Web);
                run.Status = "Success";
            }
            else throw new InvalidOperationException("Brak wyboru zbioru danych.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            run.Status = "Cancelled";
            run.Notes = "Przerwano pomiar. Nie opublikowano częściowych wyników.";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogError("Pomiar {RunId} nie powiódł się ({Kind}).", run.Id, ex.GetType().Name);
            run.Status = "Failed";
            run.Notes = "Nie udało się dokończyć pomiaru. Sprawdź dostępność indeksu i wybranego modelu.";
        }
        run.FinishedAt = DateTime.UtcNow;
        using var saveTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        db.EvaluationRuns.Add(run);
        await db.SaveChangesAsync(saveTimeout.Token);
        return run;
    }

    private static async Task<QuestionInput> SelectQuestionsAsync(
        RAGDbContext db, EvaluationInput input, Guid? botId, CancellationToken ct)
    {
        var eligible = db.Documents.AsNoTracking();
        if (botId.HasValue)
            eligible = eligible.Where(doc => db.BotDocuments.Any(link =>
                link.TenantId == doc.TenantId && link.DocumentId == doc.Id && link.BotId == botId.Value));
        if (input is TitleProbe probe)
        {
            if (probe.Limit is < 1 or > 2000)
                return new InvalidQuestion("Wybierz od 1 do 2000 dokumentów.");
            var available = eligible.Where(doc => doc.Title.Trim() != "")
                .Select(doc => new { Key = doc.Title.Trim().ToLower(), doc.Id });
            var titles = available.Select(doc => doc.Key).Distinct().OrderBy(key => key).Take(probe.Limit);
            var sources = await available.Where(doc => titles.Contains(doc.Key))
                .OrderBy(doc => doc.Key).ThenBy(doc => doc.Id).ToListAsync(ct);
            if (sources.Count == 0) return new InvalidQuestion("W tym zbiorze nie ma dokumentów z tytułem.");
            return new QuestionSet([.. sources.GroupBy(doc => doc.Key)
                .Select(group => new RetrievalQuestion(group.Key, [.. group.Select(doc => doc.Id)]))]);
        }

        if (input is not QuestionSet set || set.Questions.Count is < 1 or > 2000 ||
            set.Questions.Any(row => string.IsNullOrWhiteSpace(row.Query) || row.Query.Length > 2000 ||
                row.Expected is not { Length: > 0 and <= 100 } || row.Expected.Contains(Guid.Empty)))
            return new InvalidQuestion("Sprawdź pytania i listę oczekiwanych dokumentów.");

        var ids = set.Questions.SelectMany(row => row.Expected).Distinct().ToArray();
        if (await eligible.CountAsync(doc => ids.Contains(doc.Id), ct) != ids.Length)
            return new InvalidQuestion("Co najmniej jeden wskazany dokument nie należy do wybranego zbioru.");
        return set;
    }

    public async Task<EvaluationRunEntity?> GetEvaluationAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateTenantDbContextAsync(tenant, cancellationToken);
        return await db.EvaluationRuns.AsNoTracking().SingleOrDefaultAsync(run => run.Id == id, cancellationToken);
    }

    public async Task<List<EvaluationRunEntity>> GetRecentEvaluationsAsync(int take = 20, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateTenantDbContextAsync(tenant, cancellationToken);
        return await db.EvaluationRuns.AsNoTracking().OrderByDescending(run => run.StartedAt)
            .ThenBy(run => run.Id).Take(take).ToListAsync(cancellationToken);
    }
}
