using Microsoft.EntityFrameworkCore;
using RAGAdminPanel.Data.Entities;
using Pgvector.EntityFrameworkCore;
using System.Text.Json;

namespace RAGAdminPanel.Data;

/// <summary>
/// DbContext dla systemu RAG z PostgreSQL + pgvector
/// </summary>
public class RAGDbContext : DbContext
{
    // Pooled DbContext wymaga pojedynczego publicznego konstruktora przyjmującego tylko DbContextOptions
    public RAGDbContext(DbContextOptions<RAGDbContext> options) : base(options) { }

    // Tenant identyfikowany per‑żądanie – ustawiany przez DI po utworzeniu kontekstu
    public Guid TenantId { get; set; } = Services.TenantProvider.DefaultTenant;

    /// <summary>
    /// Dokumenty w systemie
    /// </summary>
    public DbSet<DocumentEntity> Documents { get; set; }

    /// <summary>
    /// Embeddingi dokumentów
    /// </summary>
    public DbSet<DocumentEmbeddingEntity> DocumentEmbeddings { get; set; }

    /// <summary>
    /// Ustawienia UI (JSONB per profil)
    /// </summary>
    public DbSet<UiSettingsEntity> UiSettings { get; set; }

    /// <summary>
    /// Konwersacje czatu (wiadomości trzymane jako JSONB)
    /// </summary>
    public DbSet<ChatConversationEntity> ChatConversations { get; set; }

    /// <summary>
    /// Rejestr tenantów (nazwa + Id)
    /// </summary>
    public DbSet<TenantEntity> Tenants { get; set; }
    public DbSet<BotEntity> Bots { get; set; }
    public DbSet<BotDocumentEntity> BotDocuments { get; set; }
    public DbSet<EvaluationRunEntity> EvaluationRuns { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Włącz pgvector extension
        modelBuilder.HasPostgresExtension("vector");
        modelBuilder.HasPostgresExtension("uuid-ossp");

        // Konfiguracja DocumentEntity
        modelBuilder.Entity<DocumentEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            
            entity.Property(e => e.Id)
                  .HasDefaultValueSql("uuid_generate_v4()");

            entity.Property(e => e.Title)
                  .IsRequired()
                  .HasMaxLength(500);

            entity.Property(e => e.Content)
                  .IsRequired();

            entity.Property(e => e.SourcePath)
                  .HasMaxLength(1000);

            entity.Property(e => e.FileType)
                  .HasMaxLength(50);

            entity.Property(e => e.Metadata)
                  .HasColumnType("jsonb");

            entity.Property(e => e.CreatedAt)
                  .HasDefaultValueSql("NOW()");

            entity.Property(e => e.UpdatedAt)
                  .HasDefaultValueSql("NOW()");

            // Indeksy
            entity.HasIndex(e => e.TenantId).HasDatabaseName("idx_documents_tenant");
            entity.HasIndex(e => e.Title);
            entity.HasIndex(e => e.FileType);
            entity.HasIndex(e => e.CreatedAt);
        });

        // Konfiguracja DocumentEmbeddingEntity
        modelBuilder.Entity<DocumentEmbeddingEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            
            entity.Property(e => e.Id)
                  .HasDefaultValueSql("uuid_generate_v4()");

            entity.Property(e => e.DocumentId)
                  .IsRequired();

            entity.Property(e => e.ChunkIndex)
                  .IsRequired();

            entity.Property(e => e.Content)
                  .IsRequired();

            // Konfiguracja pgvector - ujednolicony wymiar przechowywania 1536 (pad/trim na wejściu)
            entity.Property(e => e.Embedding)
                  .HasColumnType("vector(1536)");

            // Faktyczny wymiar oryginalnego embeddingu (np. 384/768/1536)
            entity.Property(e => e.EmbeddingDimension)
                  .IsRequired()
                  .HasColumnName("embedding_dimension");

            entity.Property(e => e.EmbeddingModel)
                  .IsRequired()
                  .HasMaxLength(100)
                  .HasDefaultValue("all-MiniLM-L6-v2");

            entity.Property(e => e.CreatedAt)
                  .HasDefaultValueSql("NOW()");

            // Relacja z DocumentEntity
            entity.HasOne(e => e.Document)
                  .WithMany(d => d.Embeddings)
                  .HasForeignKey(e => e.DocumentId)
                  .OnDelete(DeleteBehavior.Cascade);

            // Indeksy
            entity.HasIndex(e => e.TenantId).HasDatabaseName("idx_document_embeddings_tenant");
            entity.HasIndex(e => e.DocumentId)
                  .HasDatabaseName("idx_document_embeddings_document_id");

            entity.HasIndex(e => e.EmbeddingModel)
                  .HasDatabaseName("idx_document_embeddings_model");

            // Indeks HNSW dla wyszukiwania wektorowego
            entity.HasIndex(e => e.Embedding)
                  .HasMethod("hnsw")
                  .HasOperators("vector_cosine_ops")
                  .HasDatabaseName("idx_document_embeddings_vector");

            // Indeksy pomocnicze
            entity.HasIndex(e => e.EmbeddingDimension)
                  .HasDatabaseName("idx_document_embeddings_dimension");
        });

        // Konfiguracja UiSettingsEntity
        modelBuilder.Entity<UiSettingsEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id)
                  .HasDefaultValueSql("uuid_generate_v4()");

            entity.Property(e => e.Profile)
                  .IsRequired()
                  .HasMaxLength(100);

            entity.Property(e => e.Data)
                  .HasColumnType("jsonb");

            entity.Property(e => e.CreatedAt)
                  .HasDefaultValueSql("NOW()");
            entity.Property(e => e.UpdatedAt)
                  .HasDefaultValueSql("NOW()");

            entity.HasIndex(e => e.TenantId).HasDatabaseName("idx_ui_settings_tenant");
            entity.HasIndex(e => e.Profile)
                  .HasDatabaseName("idx_ui_settings_profile");
        });

        // Konfiguracja ChatConversationEntity
        modelBuilder.Entity<ChatConversationEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id)
                  .HasDefaultValueSql("uuid_generate_v4()");

            entity.Property(e => e.Title)
                  .IsRequired()
                  .HasMaxLength(200);

            entity.Property(e => e.MessagesJson)
                  .HasColumnType("jsonb");

            entity.Property(e => e.UpdatedAt)
                  .HasDefaultValueSql("NOW()");

            entity.HasIndex(e => e.TenantId).HasDatabaseName("idx_chat_conversations_tenant");
            entity.HasIndex(e => e.UpdatedAt)
                  .HasDatabaseName("idx_chat_conversations_updated_at");
            entity.HasIndex(e => e.BotId).HasDatabaseName("idx_chat_conversations_bot");
        });

        // Konfiguracja TenantEntity
        modelBuilder.Entity<TenantEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id)
                  .HasDefaultValueSql("uuid_generate_v4()");
            entity.Property(e => e.Name)
                  .IsRequired()
                  .HasMaxLength(200);
            entity.Property(e => e.CreatedAt)
                  .HasDefaultValueSql("NOW()");
            entity.HasIndex(e => e.Name).IsUnique();
        });

        // Konfiguracja BotEntity
        modelBuilder.Entity<BotEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasDefaultValueSql("uuid_generate_v4()");
            entity.HasIndex(e => new { e.TenantId, e.Name }).IsUnique();
            entity.HasIndex(e => e.PublicKey).IsUnique();
        });

        // Konfiguracja BotDocumentEntity (PK złożony)
        modelBuilder.Entity<BotDocumentEntity>(entity =>
        {
            entity.HasKey(e => new { e.TenantId, e.BotId, e.DocumentId });
            entity.HasOne<BotEntity>(bd => bd.Bot)
                  .WithMany(b => b.Documents)
                  .HasForeignKey(bd => new { bd.BotId })
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<DocumentEntity>(bd => bd.Document)
                  .WithMany()
                  .HasForeignKey(bd => new { bd.DocumentId })
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => new { e.TenantId, e.BotId }).HasDatabaseName("idx_bot_docs_bot");
            entity.HasIndex(e => new { e.TenantId, e.DocumentId }).HasDatabaseName("idx_bot_docs_doc");
        });

        // Globalny filtr tenantowy – korzysta z właściwości kontekstu (ustawianej po utworzeniu)
        modelBuilder.Entity<DocumentEntity>().HasQueryFilter(d => d.TenantId == TenantId);
        modelBuilder.Entity<DocumentEmbeddingEntity>().HasQueryFilter(e => e.TenantId == TenantId);
        modelBuilder.Entity<UiSettingsEntity>().HasQueryFilter(s => s.TenantId == TenantId);
        modelBuilder.Entity<ChatConversationEntity>().HasQueryFilter(c => c.TenantId == TenantId);
        modelBuilder.Entity<EvaluationRunEntity>().HasQueryFilter(e => e.TenantId == TenantId);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            // Fallback configuration - should be configured in Program.cs
            optionsBuilder.UseNpgsql("Host=localhost;Database=ragdb;Username=postgres;Password=postgres",
                x => x.UseVector());
        }
    }

    /// <summary>
    /// Wykonuje raw SQL query dla pgvector similarity search
    /// </summary>
    /// <param name="embedding">Wektor do porównania</param>
    /// <param name="threshold">Próg podobieństwa</param>
    /// <param name="limit">Maksymalna liczba wyników</param>
    /// <param name="embeddingModel">Model embeddingu do filtrowania</param>
    /// <returns>Lista embeddingów z podobieństwem</returns>
    public async Task<List<SimilaritySearchResult>> SearchSimilarAsync(
        float[] embedding, 
        double threshold = 0.7, 
        int limit = 10, 
        string? embeddingModel = null)
    {
        var embeddingVector = new Pgvector.Vector(embedding);
        
        var query = @"
            SELECT 
                e.id AS ""Id"",
                e.document_id AS ""DocumentId"",
                e.chunk_index AS ""ChunkIndex"",
                e.content AS ""Content"",
                e.embedding_model AS ""EmbeddingModel"",
                d.title AS ""DocumentTitle"",
                d.created_at AS ""CreatedAt"",
                d.file_type AS ""DocumentType"",
                1 - (e.embedding <=> @embedding) AS ""SimilarityScore""
            FROM document_embeddings e
            INNER JOIN documents d ON e.document_id = d.id
            WHERE 1 - (e.embedding <=> @embedding) >= @threshold AND e.tenant_id = @tenant";

        var parameters = new List<object>
        {
            new Npgsql.NpgsqlParameter("@embedding", embeddingVector),
            new Npgsql.NpgsqlParameter("@threshold", threshold),
            new Npgsql.NpgsqlParameter("@tenant", TenantId)
        };

        if (!string.IsNullOrEmpty(embeddingModel))
        {
            query += " AND e.embedding_model = @embeddingModel";
            parameters.Add(new Npgsql.NpgsqlParameter("@embeddingModel", embeddingModel));
        }

        query += " ORDER BY e.embedding <=> @embedding LIMIT @limit";
        parameters.Add(new Npgsql.NpgsqlParameter("@limit", limit));

        var results = await Database.SqlQueryRaw<SimilaritySearchResult>(query, parameters.ToArray())
                                   .ToListAsync();

        return results;
    }

    /// <summary>
    /// Sprawdza połączenie z bazą danych
    /// </summary>
    public async Task<bool> TestConnectionAsync()
    {
        try
        {
            return await Database.CanConnectAsync();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Sprawdza czy pgvector extension jest dostępne
    /// </summary>
    public async Task<bool> IsPgVectorAvailableAsync()
    {
        try
        {
            // 1) Standard: sprawdź rozszerzenie
            var hasExt = await Database
                .SqlQueryRaw<int>("SELECT 1 AS \"Value\" FROM pg_extension WHERE extname = 'vector' LIMIT 1")
                .FirstOrDefaultAsync();
            if (hasExt == 1) return true;

            // 2) Fallback: sprawdź typ w pg_type (niektórzy operatorzy mogą mieć ograniczony dostęp do pg_extension)
            var hasType = await Database
                .SqlQueryRaw<int>("SELECT 1 AS \"Value\" FROM pg_type WHERE typname = 'vector' LIMIT 1")
                .FirstOrDefaultAsync();
            if (hasType == 1) return true;

            // 3) Fallback: sprawdź kolumnę w naszej tabeli (udt_name powinno być 'vector')
            var hasColumn = await Database
                .SqlQueryRaw<int>("SELECT 1 AS \"Value\" FROM information_schema.columns WHERE table_name = 'document_embeddings' AND column_name = 'embedding' AND udt_name = 'vector' LIMIT 1")
                .FirstOrDefaultAsync();
            return hasColumn == 1;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// Wynik wyszukiwania podobieństwa
/// </summary>
    public class SimilaritySearchResult
{
    public Guid Id { get; set; }
    public Guid DocumentId { get; set; }
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = "";
    public string EmbeddingModel { get; set; } = "";
    public string DocumentTitle { get; set; } = "";
    public string DocumentType { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public double SimilarityScore { get; set; }
}
