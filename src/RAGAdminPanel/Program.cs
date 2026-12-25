#pragma warning disable SKEXP0010 // Experimental API usage

using Microsoft.EntityFrameworkCore;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using MudBlazor.Services;
using RAGAdminPanel;
using RAGAdminPanel.Configuration;
using RAGAdminPanel.Data;
using RAGAdminPanel.Services;

var builder = WebApplication.CreateBuilder(args);

//// Add services to the container.
//builder.Services.AddRazorPages();
//builder.Services.AddServerSideBlazor();

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Add MudBlazor services
builder.Services.AddMudServices();

// Tenant provider (scoped)
builder.Services.AddScoped<ITenantProvider, TenantProvider>();
builder.Services.AddSingleton<PanelEvents>();

// Konfiguracja RAG
builder.Services.Configure<RAGConfiguration>(
    builder.Configuration.GetSection(RAGConfiguration.SectionName));

// PostgreSQL Database with pgvector
var ragConfig = builder.Configuration.GetSection(RAGConfiguration.SectionName).Get<RAGConfiguration>()!;

// Prefer pooled factory to avoid long-lived DbContext in Blazor Server and reduce allocation costs
builder.Services.AddPooledDbContextFactory<RAGDbContext>(options =>
{
    options.UseNpgsql(ragConfig.PostgreSQL.ConnectionString, npgsqlOptions =>
    {
        npgsqlOptions.UseVector();
        npgsqlOptions.EnableRetryOnFailure(5, TimeSpan.FromSeconds(2), null);
    });
}, poolSize: 256);

// Nie rejestrujemy długowiecznego DbContext w Blazor Server – używamy wyłącznie IDbContextFactory

// Document Processing Services
builder.Services.AddScoped<IDocumentProcessorService, DocumentProcessorService>();
builder.Services.AddScoped<ITextChunkingService, TextChunkingService>();
builder.Services.AddScoped<IVectorStoreService, VectorStoreService>();
builder.Services.AddScoped<ISemanticSearchService, SemanticSearchService>();
builder.Services.AddScoped<ILLMService, LLMService>();
builder.Services.AddScoped<IGraphDatabaseService, Neo4jGraphDatabaseService>();
// Resolver embeddingów (pozwala wybierać provider per-ingestion w przyszłości)
builder.Services.AddScoped<IEmbeddingServiceResolver, EmbeddingServiceResolver>();
// Centralized Configuration Manager
builder.Services.AddScoped<RAGAdminPanel.Services.IConfigurationManager, RAGAdminPanel.Services.ConfigurationManager>();

// API Key Notification Service
builder.Services.AddScoped<IApiKeyNotificationService, ApiKeyNotificationService>();

// UI Settings + Chat Conversations (DB persistence)
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.AddScoped<IChatConversationService, ChatConversationService>();
// Evaluation
builder.Services.AddScoped<IEvaluationService, EvaluationService>();

// Main RAG Service - orchestrator of all components
builder.Services.AddScoped<IRAGService, RAGService>();
// SignalR
builder.Services.AddSignalR();
// Huby SignalR rejestrowane przez MapHub, nie wymagają AddSingleton

// Semantic Kernel setup
var kernelBuilder = builder.Services.AddKernel();

// HttpClient for external API calls
builder.Services.AddHttpClient();

// Register all embedding services unconditionally (ConfigurationManager will handle validation)
builder.Services.AddSingleton<LocalTextEncoder>();

// Keep the Azure generator keyed. Configuring Azure must not replace the local encoder.
if (!string.IsNullOrWhiteSpace(ragConfig.AzureOpenAI.ApiKey) &&
    !string.IsNullOrWhiteSpace(ragConfig.AzureOpenAI.Endpoint) &&
    !string.IsNullOrWhiteSpace(ragConfig.AzureOpenAI.EmbeddingModel))
{
    kernelBuilder.AddAzureOpenAIEmbeddingGenerator(
        deploymentName: ragConfig.AzureOpenAI.EmbeddingModel,
        endpoint: ragConfig.AzureOpenAI.Endpoint,
        apiKey: ragConfig.AzureOpenAI.ApiKey,
        serviceId: AzureOpenAIEmbeddingService.ServiceId);
}

builder.Services.AddScoped<LocalEmbeddingService>();
builder.Services.AddScoped<OpenAIEmbeddingService>();
builder.Services.AddScoped<AzureOpenAIEmbeddingService>();
builder.Services.AddScoped<GoogleGeminiEmbeddingService>();
builder.Services.AddScoped<OllamaEmbeddingService>();

// Register the default embedding service based on configuration
switch (ragConfig.EmbeddingProvider.ToLower())
{
    case "local":
        builder.Services.AddScoped<IEmbeddingService, LocalEmbeddingService>();
        break;
        
    case "openai":
        builder.Services.AddScoped<IEmbeddingService, OpenAIEmbeddingService>();
        break;
        
    case "azureopenai":
        builder.Services.AddScoped<IEmbeddingService, AzureOpenAIEmbeddingService>();
        break;
        
    case "googlegemini":
        builder.Services.AddScoped<IEmbeddingService, GoogleGeminiEmbeddingService>();
        break;

    case "ollama":
        builder.Services.AddScoped<IEmbeddingService, OllamaEmbeddingService>();
        break;
        
    default:
        // Fallback to local embeddings
        builder.Services.AddScoped<IEmbeddingService, LocalEmbeddingService>();
        break;
}

// Chat completion services (priorytet: OpenRouter > CustomOpenAI > OpenAI > Azure > Ollama)
if (!string.IsNullOrEmpty(ragConfig.OpenRouter.ApiKey))
{
    // OpenRouter: OpenAI-compatible, wymaga BaseUrl i API key
    var http = new HttpClient { BaseAddress = new Uri(ragConfig.OpenRouter.BaseUrl) };
    http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ragConfig.OpenRouter.ApiKey);
    kernelBuilder.AddOpenAIChatCompletion(
        modelId: ragConfig.OpenRouter.ChatModel,
        apiKey: ragConfig.OpenRouter.ApiKey,
        httpClient: http);
}
else if (!string.IsNullOrEmpty(ragConfig.CustomOpenAI.ApiKey))
{
    // Dowolny endpoint OpenAI‑compatible (np. DeepSeek, Together, własne proxy)
    var http = new HttpClient { BaseAddress = new Uri(ragConfig.CustomOpenAI.BaseUrl) };
    http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ragConfig.CustomOpenAI.ApiKey);
    kernelBuilder.AddOpenAIChatCompletion(
        modelId: ragConfig.CustomOpenAI.ChatModel,
        apiKey: ragConfig.CustomOpenAI.ApiKey,
        httpClient: http);
}
else if (!string.IsNullOrEmpty(ragConfig.OpenAI.ApiKey))
{
    kernelBuilder.AddOpenAIChatCompletion(
        modelId: ragConfig.OpenAI.ChatModel,
        apiKey: ragConfig.OpenAI.ApiKey);
}
else if (!string.IsNullOrEmpty(ragConfig.AzureOpenAI.ApiKey))
{
    kernelBuilder.AddAzureOpenAIChatCompletion(
        deploymentName: ragConfig.AzureOpenAI.ChatModel,
        endpoint: ragConfig.AzureOpenAI.Endpoint,
        apiKey: ragConfig.AzureOpenAI.ApiKey);
}
else if (!string.IsNullOrEmpty(ragConfig.GoogleGemini.ApiKey))
{
    // Google Gemini - używa OpenAI-compatible API przez Google AI Studio
    var http = new HttpClient { BaseAddress = new Uri(ragConfig.GoogleGemini.BaseUrl) };
    http.DefaultRequestHeaders.Add("x-goog-api-key", ragConfig.GoogleGemini.ApiKey);
    kernelBuilder.AddOpenAIChatCompletion(
        modelId: ragConfig.GoogleGemini.ChatModel,
        apiKey: ragConfig.GoogleGemini.ApiKey,
        httpClient: http);
}
else if (!string.IsNullOrEmpty(ragConfig.Ollama.BaseUrl))
{
    // Ollama – OpenAI‑compatible endpoint bez klucza
    kernelBuilder.AddOpenAIChatCompletion(
        modelId: ragConfig.Ollama.ChatModel,
        apiKey: "ollama-local",
        httpClient: new HttpClient { BaseAddress = new Uri(ragConfig.Ollama.BaseUrl) });
}

// Register all reranking services unconditionally (ConfigurationManager will handle validation)
builder.Services.AddScoped<OpenAILLMRerankerService>();
builder.Services.AddScoped<ClaudeLLMRerankerService>();
builder.Services.AddScoped<CohereRerankService>();

// Register default reranking services based on configuration
switch (ragConfig.RerankingProvider.ToLower())
{
    case "llm":
        if (!string.IsNullOrEmpty(ragConfig.OpenAI.ApiKey))
        {
            builder.Services.AddScoped<ILLMRerankerService, OpenAILLMRerankerService>();
        }
        else if (!string.IsNullOrEmpty(ragConfig.Anthropic.ApiKey))
        {
            builder.Services.AddScoped<ILLMRerankerService, ClaudeLLMRerankerService>();
        }
        break;
        
    case "cohere":
        builder.Services.AddScoped<ICohereRerankService, CohereRerankService>();
        break;
}

// PostgreSQL z pgvector (będzie dodane w następnym kroku)
// TODO: builder.Services.AddNpgsqlDataSource(ragConfig.PostgreSQL.ConnectionString);

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Prosty middleware do pobierania tenant z nagłówka X-Tenant-Id (fallback do domyślnego)
app.Use(async (context, next) =>
{
    var tenantProvider = context.RequestServices.GetRequiredService<ITenantProvider>();
    if (context.Request.Headers.TryGetValue("X-Tenant-Id", out var values))
    {
        if (Guid.TryParse(values.ToString(), out var tid))
        {
            tenantProvider.TenantId = tid;
        }
    }
    await next();
});


app.UseAntiforgery();

app.MapStaticAssets();
app.MapHub<RAGAdminPanel.Services.SettingsHub>("/hubs/settings");
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapHub<RAGAdminPanel.Services.ChatHub>("/hubs/chat");

// Ensure database is up to date and pgvector extension exists
using (var scope = app.Services.CreateScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<RAGDbContext>>();
    await using var db = await factory.CreateDbContextAsync();
    db.TenantId = RAGAdminPanel.Services.TenantProvider.DefaultTenant;
    var cfg = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<RAGConfiguration>>().Value;
    try
    {
        db.Database.Migrate();
        try
        {
            db.Database.ExecuteSqlRaw("CREATE EXTENSION IF NOT EXISTS vector");
        }
        catch { /* brak uprawnień lub już istnieje */ }

        try
        {
            // Upewnij się, że indeks HNSW istnieje, z parametrami z konfiguracji
            var m = Math.Max(4, cfg.PostgreSQL.HnswM);
            var efc = Math.Max(8, cfg.PostgreSQL.HnswEfConstruction);
            var createIndexSql = $"CREATE INDEX IF NOT EXISTS idx_document_embeddings_vector ON document_embeddings USING hnsw (embedding vector_cosine_ops) WITH (m={m}, ef_construction={efc});";
            db.Database.ExecuteSqlRaw(createIndexSql);
        }
        catch { /* indeks może istnieć/złe uprawnienia – ignoruj na starcie */ }

        // Seed default tenant jeśli brak
        try
        {
            if (!db.Tenants.Any())
            {
                db.Tenants.Add(new RAGAdminPanel.Data.Entities.TenantEntity
                {
                    Id = RAGAdminPanel.Services.TenantProvider.DefaultTenant,
                    Name = "Default"
                });
                db.SaveChanges();
            }
        }
        catch { }
    }
    catch
    {
        // Ignoruj na starcie; użytkownik może skonfigurować DB później
    }
}

app.Run();