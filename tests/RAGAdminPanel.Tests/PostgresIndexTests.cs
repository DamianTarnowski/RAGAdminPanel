using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RAGAdminPanel.Configuration;
using RAGAdminPanel.Data;
using RAGAdminPanel.Data.Entities;
using RAGAdminPanel.Models;
using RAGAdminPanel.Services;
using Xunit;

namespace RAGAdminPanel.Tests;

/// <summary>Real local ONNX inference. The service collection contains no chat or cloud client.</summary>
internal static class IndexEnvironment
{
    internal static ServiceProvider Create(string? database = null,
        Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? interceptor = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddSingleton<PanelEvents>();
        services.AddSingleton<IOptions<RAGConfiguration>>(Options.Create(new RAGConfiguration { EmbeddingProvider = "Local" }));
        services.AddSingleton<ITenantProvider>(new TenantProvider { TenantId = Guid.NewGuid() });
        services.AddPooledDbContextFactory<RAGDbContext>(options =>
        {
            options.UseNpgsql(database, postgres => postgres.UseVector().EnableRetryOnFailure(2));
            if (interceptor is not null) options.AddInterceptors(interceptor);
        }, poolSize: 4);
        services.AddSingleton<LocalTextEncoder>();
        services.AddScoped<LocalEmbeddingService>();
        services.AddScoped<IEmbeddingService>(provider => provider.GetRequiredService<LocalEmbeddingService>());
        services.AddScoped<IEmbeddingServiceResolver, EmbeddingServiceResolver>();
        services.AddScoped<ITextChunkingService, TextChunkingService>();
        services.AddScoped<IDocumentProcessorService, DocumentProcessorService>();
        services.AddScoped<IVectorStoreService, VectorStoreService>();
        services.AddScoped<IEvaluationService, EvaluationService>();
        services.AddScoped<ISettingsService, SettingsService>();
        services.AddScoped<IConfigurationManager, ConfigurationManager>();
        return services.BuildServiceProvider(validateScopes: true);
    }
}

public sealed class PostgresIndexTests : IAsyncLifetime
{
    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RAG_TEST_DB")))
                Skip = "Set RAG_TEST_DB to a migrated, disposable PostgreSQL database with pgvector.";
        }
    }

    private sealed class LostCommitReply : Microsoft.EntityFrameworkCore.Diagnostics.DbTransactionInterceptor
    {
        public bool Armed { get; set; }
        public Func<Task>? AfterWrite { get; set; }
        public Func<Task>? AfterRollback { get; set; }

        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult> TransactionCommittingAsync(
            System.Data.Common.DbTransaction transaction,
            Microsoft.EntityFrameworkCore.Diagnostics.TransactionEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            if (AfterRollback is not { } competing) return result;
            AfterRollback = null;
            await transaction.RollbackAsync(cancellationToken);
            await competing();
            throw new TimeoutException("Aborted before commit");
        }

        public override async Task TransactionCommittedAsync(System.Data.Common.DbTransaction transaction,
            Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (!Armed) return;
            Armed = false;
            if (AfterWrite is { } competing)
            {
                AfterWrite = null;
                await competing();
            }
            throw new TimeoutException("Simulated acknowledgement loss after a real commit");
        }
    }

    private readonly LostCommitReply _lostReply = new();
    private readonly ServiceProvider _services;

    public PostgresIndexTests()
    {
        _services = IndexEnvironment.Create(Environment.GetEnvironmentVariable("RAG_TEST_DB"), _lostReply);
    }
    private AsyncServiceScope _scope;
    private readonly List<Guid> _documents = [];
    private readonly List<Guid> _bots = [];
    private IServiceProvider Services => _scope.ServiceProvider;
    private ITenantProvider Tenant => Services.GetRequiredService<ITenantProvider>();
    private IDbContextFactory<RAGDbContext> Factory => Services.GetRequiredService<IDbContextFactory<RAGDbContext>>();
    private IVectorStoreService Store => Services.GetRequiredService<IVectorStoreService>();
    private IDocumentProcessorService Processor => Services.GetRequiredService<IDocumentProcessorService>();

    public async Task InitializeAsync()
    {
        _scope = _services.CreateAsyncScope();
        await using var db = await Factory.CreateTenantDbContextAsync(Tenant);
        Assert.True(await db.Database.CanConnectAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.True(await db.IsPgVectorAvailableAsync());
    }

    public async Task DisposeAsync()
    {
        try
        {
            await using var db = await Factory.CreateTenantDbContextAsync(Tenant);
            await db.EvaluationRuns.Where(run => run.TenantId == Tenant.TenantId).ExecuteDeleteAsync();
            await db.UiSettings.Where(row => row.TenantId == Tenant.TenantId && row.Profile == Profile).ExecuteDeleteAsync();
            if (_documents.Count == 0 && _bots.Count == 0) return;
            await db.BotDocuments.Where(x => x.TenantId == Tenant.TenantId && _bots.Contains(x.BotId)).ExecuteDeleteAsync();
            await db.Bots.Where(x => x.TenantId == Tenant.TenantId && _bots.Contains(x.Id)).ExecuteDeleteAsync();
            await db.Documents.Where(x => _documents.Contains(x.Id)).ExecuteDeleteAsync();
        }
        finally
        {
            await _scope.DisposeAsync();
            await _services.DisposeAsync();
        }
    }

    private async Task<Document> SourceAsync(string title, string text, int limit = 68)
    {
        var processed = await Processor.ProcessTextAsync(text, title, OptionsFor(limit));
        Assert.True(processed.Success, string.Join("; ", processed.Errors));
        var doc = Assert.IsType<Document>(processed.Document);
        _documents.Add(doc.Id);
        Assert.All(doc.Chunks, part =>
        {
            Assert.Equal(384, part.Embedding?.Length);
            Assert.Equal(text[part.StartPosition..part.EndPosition], part.Content);
        });
        return doc;
    }

    private static DocumentProcessingOptions OptionsFor(int limit) => new()
    {
        MaxChunkSize = limit, MinChunkSize = 10, ChunkOverlap = 9,
        UseSmartChunking = true, GenerateEmbeddings = true, EmbeddingProviderOverride = "Local"
    };

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task GraphProjectionReturnsExactRangesForTheSelectedOrganizationWithoutVectors()
    {
        const string text = "Stacja terenowa przy rzece. Rano było pochmurno i mgliście. " +
            "Wiatr zmienił kierunek na północny. Wieczorem padał śnieg.";
        var original = await SourceAsync("Dziennik", text);
        Assert.True(original.Chunks.Count > 1);
        await Store.StoreBatchDocumentsAsync([original]);

        var tenant = Tenant.TenantId;
        try
        {
            Tenant.TenantId = Guid.NewGuid();
            Assert.Empty(await Store.GetDocumentsForGraphAsync(10));
        }
        finally
        {
            Tenant.TenantId = tenant;
        }

        Assert.Empty(await Store.GetDocumentsForGraphAsync(0));
        var projected = Assert.Single(await Store.GetDocumentsForGraphAsync(1));
        Assert.Equal(original.Id, projected.Id);
        Assert.Equal(original.Chunks.Count, projected.Chunks.Count);
        foreach (var chunk in projected.Chunks)
        {
            var source = original.Chunks[chunk.ChunkIndex];
            Assert.Equal(original.Id, chunk.DocumentId);
            Assert.Equal(source.Id, chunk.Id);
            Assert.Equal(source.Content, chunk.Content);
            Assert.Equal(chunk.Content, projected.Content[chunk.StartPosition..chunk.EndPosition]);
            Assert.Null(chunk.Embedding);
        }
    }

    private const string Profile = "panel-test";

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task LostAcknowledgementCannotReplayAnOldValueOverANewerCommit()
    {
        var settings = Services.GetRequiredService<ISettingsService>();
        await settings.SetSettingAsync("Layout", "initial", Profile);
        _lostReply.Armed = true;
        _lostReply.AfterWrite = () => settings.SetSettingAsync("Layout", "latest", Profile);

        await settings.SetSettingAsync("Layout", "intermediate", Profile);
        Assert.Null(_lostReply.AfterWrite);
        Assert.Equal("latest", await settings.GetSettingAsync("Layout", Profile));
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task ACompetingUpdateWithTheSameTimestampCannotProveARolledBackSave()
    {
        var settings = Services.GetRequiredService<ISettingsService>();
        await settings.SetSettingAsync("Layout", "initial", Profile);
        await using (var seed = await Factory.CreateTenantDbContextAsync(Tenant))
        {
            var profile = await seed.UiSettings.SingleAsync(row => row.Profile == Profile);
            profile.UpdatedAt = DateTime.UtcNow.AddMinutes(2);
            await seed.SaveChangesAsync();
        }

        var expected = ProfileRevision.From(await settings.GetUiSettingsAsync(Profile));
        _lostReply.AfterRollback = () => settings.SetSettingAsync("Layout", "competing", Profile);
        var result = await settings.SaveProfileAsync(Tenant.TenantId, Profile, expected,
            new { Layout = "rolled back" }, new Dictionary<string, object>());

        Assert.Null(_lostReply.AfterRollback);
        Assert.True(result is ProfileChanged);
        Assert.Equal("competing", await settings.GetSettingAsync("Layout", Profile));
    }


    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task SimultaneousFirstSavesCreateOneRowAndOneNotification()
    {
        var settings = Services.GetRequiredService<ISettingsService>();
        var events = Services.GetRequiredService<PanelEvents>();
        var tenant = Tenant.TenantId;
        int local = 0, elsewhere = 0;
        using var listener = events.Listen(tenant, _ => { Interlocked.Increment(ref local); return Task.CompletedTask; });
        using var other = events.Listen(Guid.NewGuid(), _ => { Interlocked.Increment(ref elsewhere); return Task.CompletedTask; });

        var replies = await Task.WhenAll(
            settings.SaveProfileAsync(tenant, Profile, null, new { SemanticWeight = 0.3 }, new Dictionary<string, object>()),
            settings.SaveProfileAsync(tenant, Profile, null, new { SemanticWeight = 0.7 }, new Dictionary<string, object>()));

        Assert.Single(replies, reply => reply is ProfileStored);
        Assert.Single(replies, reply => reply is ProfileChanged);
        Assert.Equal(1, local);
        Assert.Equal(0, elsewhere);
        await using var verify = await Factory.CreateTenantDbContextAsync(Tenant);
        Assert.Single(await verify.UiSettings.Where(row => row.Profile == Profile).ToArrayAsync());
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task ExistingPreferencesSurviveStaleFormsOtherOrganizationsAndSingleFieldChanges()
    {
        var settings = Services.GetRequiredService<ISettingsService>();
        await settings.SaveUiSettingsAsync(Profile, new { Extra = new { Level = 9 }, SemanticWeight = 0.7 });
        var original = ProfileRevision.From(await settings.GetUiSettingsAsync(Profile));
        Assert.NotNull(original);

        var fields = new Dictionary<string, object>();
        var wrong = await settings.SaveProfileAsync(Guid.NewGuid(), Profile, original, new { SemanticWeight = 0.2 }, fields);
        Assert.True(wrong is OrganizationChanged);
        var saved = await settings.SaveProfileAsync(Tenant.TenantId, Profile, original, new { SemanticWeight = 0.6 }, fields);
        Assert.True(saved is ProfileStored);
        var stale = await settings.SaveProfileAsync(Tenant.TenantId, Profile, original, new { SemanticWeight = 0.3 }, fields);
        Assert.True(stale is ProfileChanged);
        await settings.SetSettingAsync("Layout", "compact", Profile);

        var latest = await settings.GetUiSettingsAsync(Profile);
        Assert.NotNull(latest);
        Assert.NotEqual(original, ProfileRevision.From(latest));
        using var json = System.Text.Json.JsonDocument.Parse(latest.Data);
        Assert.Equal(9, json.RootElement.GetProperty("Extra").GetProperty("Level").GetInt32());
        Assert.Equal(0.6, json.RootElement.GetProperty("SemanticWeight").GetDouble());
        Assert.Equal("compact", json.RootElement.GetProperty("Layout").GetString());
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task ACommitWithALostAcknowledgementIsRecognizedOnRetry()
    {
        var settings = Services.GetRequiredService<ISettingsService>();
        var events = Services.GetRequiredService<PanelEvents>();
        var notified = 0;
        using var listener = events.Listen(Tenant.TenantId, _ =>
        {
            Interlocked.Increment(ref notified);
            return Task.CompletedTask;
        });
        _lostReply.Armed = true;
        var saved = await settings.SaveProfileAsync(Tenant.TenantId, Profile, null, new { RrfK = 51 },
            new Dictionary<string, object>());
        Assert.False(_lostReply.Armed);
        Assert.Equal(1, notified);
        Assert.True(saved is ProfileStored);

        var actual = ProfileRevision.From(await settings.GetUiSettingsAsync(Profile));
        Assert.True(saved is ProfileStored accepted && accepted.Revision == actual);
        await using var verify = await Factory.CreateTenantDbContextAsync(Tenant);
        Assert.Single(await verify.UiSettings.Where(row => row.Profile == Profile).ToArrayAsync());
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task SeparateAndBatchWritesRoundTripEveryRangeAndRealVector()
    {
        const string text = "Pierwszy odczyt na stoku.  08:15\r\n\r\nZapis z północy. Zapis z północy. " +
            "Druga wieża kończy pomiar.\n\nŚrednia z tygodnia wyniosła 12 °C.\nKoniec.";
        var one = await SourceAsync("Zapis ręczny", text);
        var two = await SourceAsync("Zapis zbiorczy", text);
        Assert.True(one.Chunks.Count > 1);
        await Store.StoreDocumentAsync(one);
        Assert.Equal(one.Chunks.Count, await Store.StoreEmbeddingsAsync(one.Id, one.Chunks));
        await Store.StoreBatchDocumentsAsync([two]);
        foreach (var original in new[] { one, two })
        {
            var loaded = Assert.IsType<Document>(await Store.GetDocumentAsync(original.Id, true));
            Assert.Equal(original.Chunks.Count, loaded.Chunks.Count);
            foreach (var row in loaded.Chunks)
            {
                var before = original.Chunks[row.ChunkIndex];
                Assert.Equal(before.Id, row.Id);
                Assert.Equal((before.StartPosition, before.EndPosition), (row.StartPosition, row.EndPosition));
                Assert.Equal(row.Content, loaded.Content[row.StartPosition..row.EndPosition]);
                Assert.Equal(before.Embedding, row.Embedding);
            }
        }

        var source = one.Chunks[^1];
        var hits = await Store.SearchSimilarAsync(source.Embedding!, 0.99, 10, source.EmbeddingModel);
        var hit = Assert.Single(hits, item => item.Id == source.Id);
        Assert.Equal(source.StartPosition, hit.StartPosition);
        Assert.Equal(source.EndPosition, hit.EndPosition);
        Assert.Equal(source.Content, hit.Content);
        Assert.InRange(hit.SimilarityScore, 0.999, 1.001);
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task FailedReplacementRetainsThePreviousDocumentAndIndex()
    {
        var original = await SourceAsync("Szlak", "Punkt pomiarowy jest na zboczu.\n\n" + new string('b', 142));
        await Store.StoreBatchDocumentsAsync([original]);
        var oldIds = original.Chunks.Select(chunk => chunk.Id).ToArray();
        var prepared = await Processor.ReprocessDocumentAsync(original, OptionsFor(48));
        var next = Assert.IsType<Document>(prepared.Document);
        Assert.Equal(original.Id, next.Id);
        Assert.Equal(oldIds, original.Chunks.Select(chunk => chunk.Id));
        Assert.NotEqual(oldIds.Length, next.Chunks.Count);
        Assert.All(next.Chunks, chunk => Assert.Equal(next.Id, chunk.DocumentId));

        // The DB's model column has a 100-character limit. Fail the write
        // after the in-transaction delete, and verify via a fresh context.
        var model = next.Chunks[^1].EmbeddingModel;
        next.Chunks[^1].EmbeddingModel = new string('x', 101);
        await Assert.ThrowsAsync<DbUpdateException>(() => Store.ReplaceDocumentIndexAsync(next));
        var previous = await Store.GetDocumentEmbeddingsAsync(original.Id);
        Assert.Equal(oldIds, previous.Select(chunk => chunk.Id));
        next.Chunks[^1].EmbeddingModel = model;
        Assert.True(await Store.ReplaceDocumentIndexAsync(next));
        var replaced = await Store.GetDocumentEmbeddingsAsync(original.Id);
        Assert.Equal(next.Chunks.Select(chunk => chunk.Id), replaced.Select(chunk => chunk.Id));
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task FilteringHappensBeforeEitherTopOneAndTheTwoModesAgree()
    {
        const string query = "barometr";
        var first = await SourceAsync("Barometr", query);
        var selected = await SourceAsync("Stacja %_ A", "Raport z doliny. W południe barometr wskazał 1008 hPa.");
        selected.FileType = "TXT";
        await Store.StoreBatchDocumentsAsync([first, selected]);
        var bot = new BotEntity { Id = Guid.NewGuid(), Name = "Dolina", TenantId = Tenant.TenantId };
        _bots.Add(bot.Id);
        await using (var db = await Factory.CreateTenantDbContextAsync(Tenant))
        {
            db.Bots.Add(bot);
            db.BotDocuments.Add(new BotDocumentEntity
            {
                TenantId = Tenant.TenantId, BotId = bot.Id, DocumentId = selected.Id
            });
            await db.SaveChangesAsync();
        }

        var vector = first.Chunks.Single().Embedding!;
        var unfiltered = await Store.SearchSimilarAsync(vector, -1, 1);
        Assert.Equal(first.Id, Assert.Single(unfiltered).DocumentId);
        Assert.Equal(first.Id, Assert.Single(await Store.SearchDocumentsAsync(query, 1)).Id);

        SearchOptions options = new()
        {
            SimilarityThreshold = -1, MaxResults = 1, BotId = bot.Id, FileTypes = [".txt"],
            TitleIncludes = ["%_"], DocCreatedAfter = DateTime.UtcNow.AddDays(-1),
            DocCreatedBefore = DateTime.UtcNow.AddDays(1), UseReranking = false, RewriteQuery = false,
            FusionStrategy = FusionStrategy.RRF, RrfK = 7
        };
        var hits = await Store.SearchByOptionsAsync(vector, options, 32);
        Assert.Equal(selected.Id, Assert.Single(hits).DocumentId);
        Assert.Equal(selected.Id, Assert.Single(await Store.SearchDocumentsAsync(query, options)).Id);
        var search = new SemanticSearchService(Store, Services.GetRequiredService<IEmbeddingService>(), Factory,
            NullLogger<SemanticSearchService>.Instance, llmService: null, tenantProvider: Tenant);
        var combined = await search.HybridSearchAsync(query, options);
        var only = Assert.Single(combined.Results);
        Assert.Equal(1, combined.TotalFound);
        Assert.Equal(selected.Id, only.DocumentId);
        Assert.Equal(global::RAGAdminPanel.Services.MatchType.Hybrid, only.MatchInfo.MatchType);
        Assert.Equal(0.25, only.RerankScore!.Value, 5);
        Assert.Equal(selected.Content[only.StartPosition!.Value..only.EndPosition!.Value], only.Content);

        options.BotId = Guid.NewGuid();
        Assert.Empty((await search.HybridSearchAsync(query, options)).Results);
        options.BotId = null;
        options.DocCreatedBefore = DateTime.UtcNow.AddDays(-10);
        Assert.Empty((await search.HybridSearchAsync(query, options)).Results);
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task ReindexRecoversALostCommitAcknowledgementWithoutDuplicatingRows()
    {
        var doc = await SourceAsync("Wersje indeksu", "Przed rozwiązaniem. Nowa część. Kolejny zapis na końcu notatki.");
        await Store.StoreBatchDocumentsAsync([doc]);
        var old = Assert.IsType<Document>(await Store.GetDocumentAsync(doc.Id));
        var replacement = Assert.IsType<Document>((await Processor.ReprocessDocumentAsync(old, OptionsFor(28))).Document);
        _lostReply.Armed = true;
        Assert.True(await Store.ReplaceDocumentIndexAsync(replacement));
        Assert.False(_lostReply.Armed);
        var persisted = Assert.IsType<Document>(await Store.GetDocumentAsync(doc.Id, true));
        Assert.True(persisted.UpdatedAt > old.UpdatedAt);
        Assert.Equal(persisted.UpdatedAt, replacement.UpdatedAt);
        Assert.Equal(replacement.Chunks.Select(row => row.Id), persisted.Chunks.Select(row => row.Id));
        Assert.Equal(replacement.Chunks.Count, (await Store.GetDocumentEmbeddingsAsync(doc.Id)).Count);
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task ReindexBasedOnAnOlderVersionCannotReplaceANewerOne()
    {
        var doc = await SourceAsync("Wersje", "Pierwszy odczyt.\n\nDrugi odczyt.\n\nPorównanie po zamknięciu stacji.");
        await Store.StoreBatchDocumentsAsync([doc]);
        var old = Assert.IsType<Document>(await Store.GetDocumentAsync(doc.Id));
        var slower = Assert.IsType<Document>((await Processor.ReprocessDocumentAsync(old, OptionsFor(48))).Document);
        var faster = Assert.IsType<Document>((await Processor.ReprocessDocumentAsync(old, OptionsFor(38))).Document);
        Assert.True(await Store.ReplaceDocumentIndexAsync(faster));
        Assert.False(await Store.ReplaceDocumentIndexAsync(slower));
        var loaded = Assert.IsType<Document>(await Store.GetDocumentAsync(doc.Id, true));
        Assert.Equal(faster.Chunks.Select(c => c.Id), loaded.Chunks.Select(c => c.Id));
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task InvalidVectorsAreNotRankedAndDirectSearchAcceptsTheLocalDimension()
    {
        var doc = await SourceAsync("Bez wektora", "Zestawienie dzienne.");
        var actual = doc.Chunks[0].Embedding!;
        doc.Chunks[0].Embedding = [];
        await Store.StoreBatchDocumentsAsync([doc]);
        var saved = Assert.Single(await Store.GetDocumentEmbeddingsAsync(doc.Id));
        Assert.Null(saved.Embedding);
        Assert.Empty(await Store.SearchSimilarAsync(actual, -1));
        await using var db = await Factory.CreateTenantDbContextAsync(Tenant);
        Assert.Empty(await db.SearchSimilarAsync(actual));
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task NativeVectorDimensionAndWideSearchOverrideReturnTheSameRow()
    {
        var doc = await SourceAsync("Dziennik", "Wschód słońca nad jeziorem.");
        await Store.StoreBatchDocumentsAsync([doc]);
        var row = doc.Chunks.Single();
        await using var db = await Factory.CreateTenantDbContextAsync(Tenant);
        var direct = await db.SearchSimilarAsync(row.Embedding!, 0.9);
        var explicitEf = await Store.SearchSimilarAsync(row.Embedding!, 0.9, 1, null, 2000);
        Assert.Equal(row.Id, Assert.Single(direct).Id);
        Assert.Equal(row.Id, Assert.Single(explicitEf).Id);
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task ContextFollowsTheMatchedModelAndIncludesTheMatchedPassage()
    {
        var doc = await SourceAsync("Wersje indeksu", "Temperatura powietrza na wysokości dwóch metrów. " +
            "Druga seria dotyczy temperatury gruntu. Wynik zapisano w południe.", 48);
        await Store.StoreBatchDocumentsAsync([doc]);
        var old = doc.Chunks[1];
        var newer = await SourceAsync("Inne okna", doc.Content, 32);
        foreach (var chunk in newer.Chunks) chunk.EmbeddingModel += "/alternate";
        await Store.StoreEmbeddingsAsync(doc.Id, newer.Chunks);
        var search = new SemanticSearchService(Store, Services.GetRequiredService<IEmbeddingService>(), Factory,
            NullLogger<SemanticSearchService>.Instance, llmService: null, tenantProvider: Tenant);
        var result = await search.SearchByEmbeddingAsync(old.Embedding!, new()
        {
            SimilarityThreshold = 0.99, EmbeddingModel = old.EmbeddingModel, IncludeContext = true, ContextChunks = 1
        });
        var match = Assert.Single(result.Results, row => row.Id == old.Id);
        Assert.Equal(doc.Content[doc.Chunks[0].StartPosition..doc.Chunks[2].EndPosition], match.ExtendedContext);
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task ManyIdenticalHitsCannotConsumeTheEntireHybridDocumentBudget()
    {
        var longDoc = await SourceAsync("Powtórzenia", string.Join(" ", Enumerable.Repeat("Sosna.", 18)), 16);
        var other = await SourceAsync("Drugi wpis", "Wschód księżyca w lesie.");
        await Store.StoreBatchDocumentsAsync([longDoc, other]);
        var search = new SemanticSearchService(Store, Services.GetRequiredService<IEmbeddingService>(), Factory,
            NullLogger<SemanticSearchService>.Instance, llmService: null, tenantProvider: Tenant);
        var results = await search.HybridSearchAsync("Sosna.", new()
        {
            UseReranking = false, RewriteQuery = false, SimilarityThreshold = -1,
            IncludeContext = false, MaxResults = 2, FusionStrategy = FusionStrategy.RRF
        });
        Assert.Equal(2, results.Results.Count);
        Assert.Equal(2, results.TotalFound);
        Assert.Equal(longDoc.Id, results.Results[0].DocumentId);
        Assert.Equal(other.Id, results.Results[1].DocumentId);
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task MetadataSurvivesAContextChange()
    {
        var doc = await SourceAsync("Znaki", "Warunki o ósmej.\r\n\r\nWarunki o dziewiątej.");
        await Store.StoreBatchDocumentsAsync([doc]);
        var loaded = Assert.IsType<Document>(await Store.GetDocumentAsync(doc.Id, true));
        var first = loaded.Chunks.First();
        Assert.Equal(doc.Chunks[0].Metadata["boundaryType"].ToString(), first.Metadata["boundaryType"].ToString());
        Assert.Equal("0", first.Metadata["overlap"].ToString());
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task Evaluation_Starts_And_Completes_With_Metrics()
    {
        var doc = await SourceAsync("Wiatromierz", "Pomiar wiatru na przełęczy.");
        await Store.StoreBatchDocumentsAsync([doc]);
        var eval = Services.GetRequiredService<IEvaluationService>();
        var run = await eval.StartEvaluationAsync(datasetSize: 10, profile: "default");
        var saved = Assert.IsType<EvaluationRunEntity>(await eval.GetEvaluationAsync(run.Id));
        Assert.Equal("Success", saved.Status);
        Assert.Equal(1, saved.DatasetSize);
        var report = Assert.IsType<RetrievalReport>(RetrievalReport.Read(saved.MetricsJson));
        Assert.Equal("titles", report.Source);
        Assert.Equal(1d, report.HitRate);
        Assert.Null(report.WithVectorCandidates);
        Assert.Equal(doc.Id, Assert.Single(report.Cases).Retrieved.Single());
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task LabeledEvaluationRecordsFailuresAndNeverInventsAnAnswerScore()
    {
        var first = await SourceAsync("Barometr", "Pomiar ciśnienia.");
        var second = await SourceAsync("Wiatr", "Kierunek wiatru.");
        await Store.StoreBatchDocumentsAsync([first, second]);
        var eval = Services.GetRequiredService<IEvaluationService>();
        var batch = new QuestionSet([new("barometr", [first.Id]), new("barometr", [second.Id])]);
        var run = await eval.MeasureAsync(batch, "tabela", null, new() { UseHybridSearch = false }, null, default);
        Assert.Equal("Success", run.Status);
        var report = Assert.IsType<RetrievalReport>(RetrievalReport.Read(run.MetricsJson));
        Assert.Equal(0.5, report.HitRate);
        Assert.Equal(0.5, report.MeanReciprocalRank);
        Assert.Equal(0.5, report.Recall);
        Assert.DoesNotContain("faithfulness", run.MetricsJson);
        Assert.DoesNotContain("barometr", run.MetricsJson);

        var missing = await eval.MeasureAsync(batch, "inne", Guid.NewGuid(), new() { UseHybridSearch = false }, null, default);
        Assert.Equal("Rejected", missing.Status);
        Assert.Null(RetrievalReport.Read(missing.MetricsJson));
        var hybrid = await eval.MeasureAsync(batch, "lokalnie", null,
            new() { UseHybridSearch = true, SearchOptions = new() { FusionStrategy = FusionStrategy.RRF } }, null, default);
        Assert.Equal("Success", hybrid.Status);
        Assert.Equal(2, RetrievalReport.Read(hybrid.MetricsJson)!.WithVectorCandidates);
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task RepeatedTitlesMakeOneProbeWithEveryEligibleSource()
    {
        var first = await SourceAsync("Regulamin", "Regulamin wypożyczeń.");
        var second = await SourceAsync("  REGULAMIN ", "Regulamin zwrotu sprzętu.");
        await Store.StoreBatchDocumentsAsync([first, second]);
        var eval = Services.GetRequiredService<IEvaluationService>();
        var run = await eval.StartEvaluationAsync(1);
        Assert.Equal("Success", run.Status);
        var report = Assert.IsType<RetrievalReport>(RetrievalReport.Read(run.MetricsJson));
        var probe = Assert.Single(report.Cases);
        Assert.Equal(new[] { first.Id, second.Id }.Order(), probe.Expected.Order());
        Assert.Equal(1d, report.MeanReciprocalRank);
        Assert.Equal(1d, report.Recall);
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task CancellationAtEntryCannotLeaveARunningReport()
    {
        var eval = Services.GetRequiredService<IEvaluationService>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var run = await eval.StartEvaluationAsync(10, cancellationToken: cts.Token);
        Assert.Equal("Cancelled", run.Status);
        var saved = Assert.IsType<EvaluationRunEntity>(await eval.GetEvaluationAsync(run.Id));
        Assert.Equal("Cancelled", saved.Status);
        Assert.NotNull(saved.FinishedAt);
        Assert.Null(RetrievalReport.Read(saved.MetricsJson));
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task EmptyCorpusAndCancelledMeasurementsHaveNoScores()
    {
        var eval = Services.GetRequiredService<IEvaluationService>();
        var empty = await eval.StartEvaluationAsync();
        Assert.Equal("Rejected", empty.Status);
        Assert.Null(RetrievalReport.Read(empty.MetricsJson));
        var item = await SourceAsync("Chmury", "Na niebie obserwujemy chmury.");
        await Store.StoreBatchDocumentsAsync([item]);
        using var cts = new CancellationTokenSource();
        var result = await eval.MeasureAsync(new TitleProbe(3), "przerwane", null, null, new StopAtStart(cts), cts.Token);
        Assert.Equal("Cancelled", result.Status);
        Assert.Null(RetrievalReport.Read(result.MetricsJson));
        Assert.Equal("Cancelled", (await eval.GetEvaluationAsync(result.Id))!.Status);
    }

    private sealed class StopAtStart(CancellationTokenSource cts) : IProgress<(int Completed, int Total)>
    {
        public void Report((int Completed, int Total) value) => cts.Cancel();
    }

    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task LegacyUnlocatedRowsRemainUnlocated()
    {
        var doc = await SourceAsync("Wpis", "Pierwsze zdanie. Drugie zdanie.");
        doc.Chunks[0].StartPosition = 3;
        doc.Chunks[0].EndPosition = doc.Content.Length + 3;
        await Store.StoreBatchDocumentsAsync([doc]);
        var stored = Assert.Single(await Store.GetDocumentEmbeddingsAsync(doc.Id));
        Assert.Null(stored.StartPosition);
        Assert.Null(stored.EndPosition);
        var hit = Assert.Single(await Store.SearchSimilarAsync(doc.Chunks[0].Embedding!, 0.99));
        Assert.Null(hit.StartPosition);
        Assert.Null(hit.EndPosition);
    }
}
