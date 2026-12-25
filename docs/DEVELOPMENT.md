# 🔧 Development Guide

**Materiał archiwalny.** Ta notatka opisuje wcześniejszy etap projektu. Zobacz [aktualną dokumentację](README.md) i [zakres weryfikacji](TESTS.md).

## 🎯 Overview

This guide covers setting up the development environment, contributing guidelines, testing strategies, and debugging techniques for the RAG system.

## 🛠️ Development Environment Setup

### Prerequisites

- [.NET 9 SDK](https://dotnet.microsoft.com/download) (latest version)
- [Visual Studio 2024](https://visualstudio.microsoft.com/) or [VS Code](https://code.visualstudio.com/)
- [PostgreSQL 16+](https://www.postgresql.org/download/) with [pgvector extension](https://github.com/pgvector/pgvector)
- [Docker Desktop](https://www.docker.com/products/docker-desktop) (recommended)
- [Git](https://git-scm.com/)

### Required VS Code Extensions

```json
{
    "recommendations": [
        "ms-dotnettools.csharp",
        "ms-dotnettools.csdevkit", 
        "ms-vscode.vscode-json",
        "ms-azuretools.vscode-docker",
        "formulahendry.dotnet-test-explorer",
        "jmrog.vscode-nuget-package-manager"
    ]
}
```

### IDE Setup

#### Visual Studio 2024
1. Install **ASP.NET and web development** workload
2. Install **Data storage and processing** workload
3. Enable **Blazor Server** templates
4. Install **GitHub Copilot** (optional)

#### VS Code
1. Install **C# Dev Kit** extension
2. Install **PostgreSQL** extension for database management
3. Configure **debugging** for .NET projects

## 🏗️ Project Structure

```
RAG/
├── 📁 src/
│   └── 📁 RAGAdminPanel/                    # Main application
│       ├── 📁 Configuration/               # Configuration classes
│       ├── 📁 Data/                        # EF Core entities and DbContext
│       │   └── 📁 Entities/                # Database entities
│       ├── 📁 Models/                      # Domain models
│       ├── 📁 Services/                    # Business logic services
│       ├── 📁 Pages/                       # Blazor pages
│       ├── 📁 Shared/                      # Shared Blazor components
│       └── 📁 wwwroot/                     # Static assets
├── 📁 tests/                               # Test projects
│   ├── 📁 RAGSystem.UnitTests/             # Unit tests
│   ├── 📁 RAGSystem.IntegrationTests/      # Integration tests
│   └── 📁 RAGSystem.LoadTests/             # Performance tests
├── 📁 docs/                                # Documentation
├── 📁 scripts/                             # Build and deployment scripts
├── 📁 init-scripts/                        # Database initialization
├── 🐳 docker-compose.yml                   # Container orchestration
├── 🐳 Dockerfile                           # Application container
├── 📄 README.md                            # Project overview
└── 🔧 .gitignore                           # Git ignore rules
```

## 🚀 Getting Started

### 1. Clone and Setup

```bash
# Clone repository
git clone https://github.com/your-org/rag-system.git
cd rag-system

# Restore dependencies
dotnet restore

# Build solution
dotnet build

# Install development tools
dotnet tool install --global dotnet-ef
dotnet tool install --global dotnet-dump
dotnet tool install --global dotnet-trace
```

### 2. Database Setup

#### Option A: Docker (Recommended)
```bash
# Start PostgreSQL with pgvector
docker-compose up -d postgres

# Verify extension installation
docker exec -it rag-postgres psql -U postgres -d ragdb -c "CREATE EXTENSION IF NOT EXISTS vector;"
```

#### Option B: Local PostgreSQL
```sql
-- Connect as superuser and create database
CREATE DATABASE ragdb;
\c ragdb;

-- Install pgvector extension
CREATE EXTENSION vector;

-- Create user and grant permissions
CREATE USER rag_user WITH PASSWORD 'password';
GRANT ALL PRIVILEGES ON DATABASE ragdb TO rag_user;
```

### 3. Configuration

```bash
# Copy development settings
cp src/RAGAdminPanel/appsettings.json src/RAGAdminPanel/appsettings.Development.json

# Edit development configuration
code src/RAGAdminPanel/appsettings.Development.json
```

Update with your settings:
```json
{
  "RAGConfiguration": {
    "PostgreSQL": {
      "ConnectionString": "Host=localhost;Database=ragdb;Username=postgres;Password=postgres"
    },
    "EmbeddingProvider": "Local",
    "OpenAI": {
      "ApiKey": "your-openai-key-for-testing"
    }
  }
}
```

### 4. Run Application

```bash
cd src/RAGAdminPanel
dotnet run

# Application available at:
# https://localhost:5001
# http://localhost:5000
```

### 5. Verify Installation

```bash
# Health check endpoint
curl https://localhost:5001/health

# Check database connection
dotnet ef database update --project src/RAGAdminPanel
```

## 🧪 Testing Strategy

### Unit Tests

Location: `tests/RAGAdminPanel.Tests/`

```bash
# Uruchom testy jednostkowe
dotnet test tests/RAGAdminPanel.Tests/
```

#### Example Unit Test

```csharp
[TestClass]
public class DocumentProcessorServiceTests
{
    private IDocumentProcessorService _documentProcessor;
    private ITextChunkingService _textChunking;
    private IEmbeddingService _embeddingService;

    [TestInitialize]
    public void Setup()
    {
        _textChunking = new Mock<ITextChunkingService>().Object;
        _embeddingService = new Mock<IEmbeddingService>().Object;
        _documentProcessor = new DocumentProcessorService(_textChunking, _embeddingService, Mock.Of<ILogger<DocumentProcessorService>>());
    }

    [TestMethod]
    public async Task ProcessTextAsync_ValidInput_ReturnsSuccess()
    {
        // Arrange
        var text = "Sample document content for testing.";
        var title = "Test Document";

        // Act
        var result = await _documentProcessor.ProcessTextAsync(text, title);

        // Assert
        Assert.IsTrue(result.Success);
        Assert.IsNotNull(result.Document);
        Assert.AreEqual(title, result.Document.Title);
        Assert.AreEqual(text, result.Document.Content);
    }

    [TestMethod]
    public async Task ProcessDocumentAsync_UnsupportedFormat_ThrowsException()
    {
        // Arrange
        var file = CreateMockFile("test.xyz", "application/octet-stream");

        // Act & Assert
        await Assert.ThrowsExceptionAsync<NotSupportedException>(
            () => _documentProcessor.ProcessDocumentAsync(file)
        );
    }
}
```

### Integration Tests

Location: `tests/RAGSystem.IntegrationTests/`

```bash
# Run integration tests (requires test database)
dotnet test tests/RAGSystem.IntegrationTests/

# Run with specific environment
ASPNETCORE_ENVIRONMENT=Testing dotnet test tests/RAGSystem.IntegrationTests/
```

#### Example Integration Test

```csharp
[TestClass]
public class RAGServiceIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public RAGServiceIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
        _client = _factory.CreateClient();
    }

    [TestMethod]
    public async Task QueryAsync_WithRealDatabase_ReturnsValidResponse()
    {
        // Arrange
        var ragService = _factory.Services.GetRequiredService<IRAGService>();
        
        // First, ingest a test document
        await ragService.IngestTextAsync("Test", "This is test content about authentication.");

        // Act
        var response = await ragService.QueryAsync("How does authentication work?");

        // Assert
        Assert.IsNotNull(response);
        Assert.IsTrue(response.SearchResults.Results.Any());
        Assert.IsTrue(response.OverallConfidence > 0);
    }
}
```

### Load Tests

Location: `tests/RAGSystem.LoadTests/`

```csharp
[TestClass]
public class RAGPerformanceTests
{
    [TestMethod]
    public async Task QueryAsync_ConcurrentRequests_MaintainsPerformance()
    {
        var ragService = GetRAGService();
        var queries = GenerateTestQueries(100);
        var tasks = new List<Task<RAGResponse>>();

        var stopwatch = Stopwatch.StartNew();

        // Execute 100 concurrent queries
        foreach (var query in queries)
        {
            tasks.Add(ragService.QueryAsync(query));
        }

        var responses = await Task.WhenAll(tasks);
        stopwatch.Stop();

        // Assertions
        Assert.AreEqual(100, responses.Length);
        Assert.IsTrue(responses.All(r => r != null));
        Assert.IsTrue(stopwatch.ElapsedMilliseconds < 30000); // 30 seconds max
        
        var avgResponseTime = responses.Average(r => r.Performance.TotalResponseTime.TotalMilliseconds);
        Assert.IsTrue(avgResponseTime < 5000); // 5 seconds average
    }
}
```

## 🐛 Debugging

### Debug Configuration

`.vscode/launch.json`:
```json
{
    "version": "0.2.0",
    "configurations": [
        {
            "name": "RAG System Debug",
            "type": "coreclr",
            "request": "launch",
            "preLaunchTask": "build",
            "program": "${workspaceFolder}/src/RAGAdminPanel/bin/Debug/net9.0/RAGAdminPanel.dll",
            "args": [],
            "cwd": "${workspaceFolder}/src/RAGAdminPanel",
            "console": "internalConsole",
            "stopAtEntry": false,
            "env": {
                "ASPNETCORE_ENVIRONMENT": "Development",
                "ASPNETCORE_URLS": "https://localhost:5001;http://localhost:5000"
            }
        }
    ]
}
```

### Debug Tasks

`.vscode/tasks.json`:
```json
{
    "version": "2.0.0",
    "tasks": [
        {
            "label": "build",
            "command": "dotnet",
            "type": "process",
            "args": ["build", "${workspaceFolder}/RAGAdminPanel.sln"],
            "problemMatcher": "$msCompile"
        },
        {
            "label": "watch",
            "command": "dotnet",
            "type": "process",
            "args": ["watch", "run", "--project", "${workspaceFolder}/src/RAGAdminPanel"],
            "problemMatcher": "$msCompile"
        }
    ]
}
```

### Logging Configuration

For debugging, enhance logging in `appsettings.Development.json`:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Debug",
      "Microsoft.AspNetCore": "Information",
      "Microsoft.EntityFrameworkCore": "Information",
      "RAGAdminPanel.Services": "Trace",
      "Microsoft.SemanticKernel": "Debug"
    }
  }
}
```

### Common Debugging Scenarios

#### 1. Database Connection Issues

```csharp
// Add to Startup or Program.cs for debugging
services.AddDbContext<RAGDbContext>(options =>
{
    options.UseNpgsql(connectionString, npgsqlOptions =>
    {
        npgsqlOptions.UseVector();
    });
    
    // Enable sensitive data logging for development
    if (builder.Environment.IsDevelopment())
    {
        options.EnableSensitiveDataLogging();
        options.EnableDetailedErrors();
    }
});
```

#### 2. Vector Search Problems

```csharp
public async Task<List<SimilaritySearchResult>> SearchSimilarAsync(
    float[] queryEmbedding, 
    double threshold = 0.7, 
    int maxResults = 10)
{
    _logger.LogDebug("Executing similarity search with threshold {Threshold} and {MaxResults} max results", 
        threshold, maxResults);
    
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
        var results = await _dbContext.SearchSimilarAsync(queryEmbedding, threshold, maxResults);
        
        stopwatch.Stop();
        _logger.LogDebug("Similarity search completed in {ElapsedMs}ms, found {ResultCount} results", 
            stopwatch.ElapsedMilliseconds, results.Count);
            
        return results;
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Error during similarity search");
        throw;
    }
}
```

#### 3. LLM Generation Issues

```csharp
public async Task<LLMResponse> GenerateResponseAsync(string userQuery, List<SearchResultItem> searchResults)
{
    _logger.LogDebug("Generating LLM response for query: '{Query}' with {SourceCount} sources", 
        userQuery, searchResults.Count);
    
    var prompt = BuildPrompt(userQuery, searchResults);
    _logger.LogTrace("Generated prompt: {Prompt}", prompt);
    
    try
    {
        var response = await _kernel.InvokePromptAsync(prompt);
        _logger.LogDebug("LLM response generated successfully");
        return MapResponse(response);
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Failed to generate LLM response");
        throw;
    }
}
```

## 🏗️ Code Architecture

### Service Layer Pattern

```csharp
// Service interface
public interface IDocumentProcessorService
{
    Task<DocumentProcessingResult> ProcessDocumentAsync(IBrowserFile file);
}

// Service implementation
public class DocumentProcessorService : IDocumentProcessorService
{
    private readonly ILogger<DocumentProcessorService> _logger;
    private readonly ITextChunkingService _textChunking;
    
    public DocumentProcessorService(
        ILogger<DocumentProcessorService> logger,
        ITextChunkingService textChunking)
    {
        _logger = logger;
        _textChunking = textChunking;
    }
    
    public async Task<DocumentProcessingResult> ProcessDocumentAsync(IBrowserFile file)
    {
        // Implementation
    }
}

// Registration in Program.cs
builder.Services.AddScoped<IDocumentProcessorService, DocumentProcessorService>();
```

### Repository Pattern (Vector Store)

```csharp
public interface IVectorStoreService
{
    Task<Guid> StoreDocumentAsync(Document document);
    Task<Document?> GetDocumentAsync(Guid id);
    Task<List<SimilaritySearchResult>> SearchSimilarAsync(float[] embedding);
}

public class VectorStoreService : IVectorStoreService
{
    private readonly RAGDbContext _dbContext;
    
    public VectorStoreService(RAGDbContext dbContext)
    {
        _dbContext = dbContext;
    }
    
    // Implementation...
}
```

### Configuration Pattern

```csharp
// Configuration model
public class RAGConfiguration
{
    public const string SectionName = "RAGConfiguration";
    
    public string EmbeddingProvider { get; set; } = "Local";
    public PostgreSQLConfiguration PostgreSQL { get; set; } = new();
    public OpenAIConfiguration OpenAI { get; set; } = new();
}

// Registration
builder.Services.Configure<RAGConfiguration>(
    builder.Configuration.GetSection(RAGConfiguration.SectionName));

// Usage in services
public class SomeService
{
    private readonly RAGConfiguration _config;
    
    public SomeService(IOptionsSnapshot<RAGConfiguration> config)
    {
        _config = config.Value;
    }
}
```

## 📝 Contributing Guidelines

### Branch Strategy

```bash
# Feature development
git checkout -b feature/semantic-search-improvements
git checkout -b feature/azure-openai-integration

# Bug fixes
git checkout -b bugfix/vector-search-timeout

# Hotfixes
git checkout -b hotfix/critical-security-fix
```

### Commit Message Format

```
type(scope): brief description

Detailed explanation of changes made.

Closes #123
```

**Types:**
- `feat`: New feature
- `fix`: Bug fix
- `docs`: Documentation changes
- `style`: Code style changes
- `refactor`: Code refactoring
- `test`: Adding or updating tests
- `chore`: Maintenance tasks

**Examples:**
```bash
git commit -m "feat(search): add hybrid search functionality

Implements combination of semantic and full-text search with configurable weights.
Includes new reranking strategies and performance optimizations.

Closes #45"

git commit -m "fix(vector): resolve pgvector connection timeout

Increases connection timeout and adds retry logic for vector operations.
Improves error handling and logging for database connection issues.

Fixes #67"
```

### Code Review Checklist

#### ✅ **Code Quality**
- [ ] Follows C# coding conventions
- [ ] Proper error handling and logging
- [ ] No code duplication
- [ ] Appropriate use of async/await
- [ ] Dependency injection properly used

#### ✅ **Testing**
- [ ] Unit tests added/updated
- [ ] Integration tests pass
- [ ] Edge cases covered
- [ ] Performance impact considered

#### ✅ **Documentation**
- [ ] XML documentation for public APIs
- [ ] README updated if needed
- [ ] Configuration changes documented

#### ✅ **Security**
- [ ] No sensitive data in code
- [ ] Input validation added
- [ ] SQL injection prevention
- [ ] XSS protection in place

### Performance Guidelines

#### Database Operations
```csharp
// ✅ Good: Use async operations
var documents = await _dbContext.Documents.ToListAsync();

// ❌ Bad: Blocking operations
var documents = _dbContext.Documents.ToList();

// ✅ Good: Specific queries
var recentDocs = await _dbContext.Documents
    .Where(d => d.CreatedAt > DateTime.UtcNow.AddDays(-30))
    .Select(d => new { d.Id, d.Title })
    .ToListAsync();

// ❌ Bad: Loading entire entities
var recentDocs = await _dbContext.Documents
    .Where(d => d.CreatedAt > DateTime.UtcNow.AddDays(-30))
    .ToListAsync();
```

#### Memory Management
```csharp
// ✅ Good: Dispose resources
using var stream = new MemoryStream();
using var reader = new StreamReader(stream);

// ✅ Good: Use ConfigureAwait(false) in libraries
var result = await SomeAsyncOperation().ConfigureAwait(false);

// ✅ Good: Streaming large files
public async Task ProcessLargeFileAsync(Stream fileStream)
{
    using var reader = new StreamReader(fileStream);
    await foreach (var line in reader.ReadLinesAsync())
    {
        // Process line by line
    }
}
```

### Code Style

#### Naming Conventions
```csharp
// ✅ Public members: PascalCase
public class DocumentProcessor
{
    public async Task<ProcessingResult> ProcessDocumentAsync(Document doc) { }
}

// ✅ Private members: _camelCase
private readonly ILogger<DocumentProcessor> _logger;
private readonly DocumentOptions _options;

// ✅ Local variables: camelCase
var processingResult = await ProcessDocumentAsync(document);
var chunkCount = document.Chunks.Count;

// ✅ Constants: PascalCase
public const string DefaultEmbeddingModel = "all-MiniLM-L6-v2";
private const int MaxRetryAttempts = 3;
```

#### Documentation
```csharp
/// <summary>
/// Processes documents and generates embeddings for semantic search.
/// </summary>
/// <param name="file">The uploaded file to process</param>
/// <param name="options">Processing options including chunking parameters</param>
/// <param name="cancellationToken">Cancellation token for async operation</param>
/// <returns>Processing result with generated embeddings and metadata</returns>
/// <exception cref="DocumentProcessingException">Thrown when file format is not supported</exception>
public async Task<DocumentProcessingResult> ProcessDocumentAsync(
    IBrowserFile file,
    DocumentProcessingOptions? options = null,
    CancellationToken cancellationToken = default)
{
    // Implementation
}
```

## 🚀 Build and Deployment

### Local Development

```bash
# Watch for changes and auto-reload
cd src/RAGAdminPanel
dotnet watch run

# Hot reload for faster development
dotnet watch run --non-interactive
```

### Production Build

```bash
# Publish for production
dotnet publish src/RAGAdminPanel -c Release -o ./publish

# Create Docker image
docker build -t rag-system:latest .

# Run with Docker Compose
docker-compose up --build
```

### CI/CD Pipeline Example

`.github/workflows/ci.yml`:
```yaml
name: CI/CD Pipeline

on:
  push:
    branches: [ main, develop ]
  pull_request:
    branches: [ main ]

jobs:
  test:
    runs-on: ubuntu-latest
    
    services:
      postgres:
        image: pgvector/pgvector:pg16
        env:
          POSTGRES_PASSWORD: postgres
          POSTGRES_DB: ragdb_test
        options: >-
          --health-cmd pg_isready
          --health-interval 10s
          --health-timeout 5s
          --health-retries 5

    steps:
    - uses: actions/checkout@v4
    
    - name: Setup .NET
      uses: actions/setup-dotnet@v4
      with:
        dotnet-version: '9.0.x'
        
    - name: Restore dependencies
      run: dotnet restore
      
    - name: Build
      run: dotnet build --no-restore
      
    - name: Test
      run: dotnet test --no-build --verbosity normal --collect:"XPlat Code Coverage"
      env:
        RAGConfiguration__PostgreSQL__ConnectionString: "Host=localhost;Database=ragdb_test;Username=postgres;Password=postgres"
        
    - name: Upload coverage reports
      uses: codecov/codecov-action@v3
```

## 🔍 Troubleshooting

### Common Issues

#### PostgreSQL Connection
```bash
# Check PostgreSQL is running
docker ps | grep postgres

# Check logs
docker logs rag-postgres

# Test connection
psql -h localhost -U postgres -d ragdb -c "SELECT version();"
```

#### pgvector Extension
```sql
-- Check if extension is installed
SELECT * FROM pg_extension WHERE extname = 'vector';

-- Install if missing
CREATE EXTENSION IF NOT EXISTS vector;
```

#### Build Issues
```bash
# Clear NuGet cache
dotnet nuget locals all --clear

# Restore packages
dotnet restore --force

# Clean and rebuild
dotnet clean && dotnet build
```

This development guide provides a comprehensive foundation for contributing to and maintaining the RAG system. Follow these guidelines to ensure code quality, performance, and maintainability.
