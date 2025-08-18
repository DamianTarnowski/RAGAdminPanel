# 🤝 Contributing to RAG System

We welcome contributions to the RAG System! This document provides guidelines for contributing to the project.

## 📋 Table of Contents

- [Code of Conduct](#code-of-conduct)
- [Getting Started](#getting-started)
- [Development Process](#development-process)
- [Pull Request Process](#pull-request-process)
- [Code Standards](#code-standards)
- [Testing Requirements](#testing-requirements)
- [Documentation Guidelines](#documentation-guidelines)
- [Issue Reporting](#issue-reporting)
- [Community](#community)

## 📜 Code of Conduct

This project and everyone participating in it is governed by our Code of Conduct. By participating, you are expected to uphold this code.

### Our Pledge

We pledge to make participation in our project a harassment-free experience for everyone, regardless of age, body size, disability, ethnicity, gender identity and expression, level of experience, nationality, personal appearance, race, religion, or sexual identity and orientation.

### Expected Behavior

- Use welcoming and inclusive language
- Be respectful of differing viewpoints and experiences
- Gracefully accept constructive criticism
- Focus on what is best for the community
- Show empathy towards other community members

## 🚀 Getting Started

### Prerequisites

1. **.NET 9 SDK** - [Download](https://dotnet.microsoft.com/download)
2. **PostgreSQL 16+** with **pgvector** extension
3. **Docker** (recommended for development)
4. **Git** for version control

### Setting Up Development Environment

1. **Fork and Clone**
   ```bash
   git clone https://github.com/your-username/rag-system.git
   cd rag-system
   ```

2. **Setup Development Environment**
   ```bash
   # Restore dependencies
   dotnet restore
   
   # Start development database
   docker-compose up -d postgres
   
   # Run application
   cd src/RAGAdminPanel
   dotnet run
   ```

3. **Verify Setup**
   - Application runs at `https://localhost:5001`
   - Database connection works
   - All tests pass: `dotnet test`

## 🔄 Development Process

### Branch Strategy

- **main** - Production-ready code
- **develop** - Integration branch for features
- **feature/*** - New features
- **bugfix/*** - Bug fixes
- **hotfix/*** - Critical production fixes

### Workflow

1. **Create Issue** - Describe the feature/bug
2. **Create Branch** - From develop (or main for hotfixes)
3. **Develop** - Write code following our standards
4. **Test** - Ensure all tests pass
5. **Document** - Update documentation if needed
6. **Pull Request** - Submit for review

### Branch Naming Convention

```bash
# Features
feature/semantic-search-improvements
feature/azure-openai-integration

# Bug fixes
bugfix/vector-search-timeout
bugfix/file-upload-validation

# Hotfixes
hotfix/security-vulnerability-fix
```

## 📝 Pull Request Process

### Before Submitting

- [ ] Code follows our style guidelines
- [ ] Self-review of your code
- [ ] All tests pass locally
- [ ] New tests added for new functionality
- [ ] Documentation updated
- [ ] Commit messages follow convention

### PR Title Format

```
type(scope): brief description

Examples:
feat(search): add hybrid search functionality
fix(vector): resolve pgvector connection timeout  
docs(api): update endpoint documentation
style(ui): improve button hover effects
refactor(services): extract common validation logic
test(integration): add document processing tests
chore(deps): update semantic kernel to 1.32.0
```

### PR Description Template

```markdown
## Description
Brief description of changes made.

## Type of Change
- [ ] Bug fix (non-breaking change which fixes an issue)
- [ ] New feature (non-breaking change which adds functionality)
- [ ] Breaking change (fix or feature that would cause existing functionality to not work as expected)
- [ ] Documentation update

## Testing
- [ ] Unit tests added/updated
- [ ] Integration tests added/updated
- [ ] Manual testing completed

## Screenshots (if applicable)
Add screenshots of UI changes.

## Checklist
- [ ] My code follows the project's style guidelines
- [ ] I have performed a self-review of my code
- [ ] I have commented my code, particularly in hard-to-understand areas
- [ ] I have made corresponding changes to the documentation
- [ ] My changes generate no new warnings
- [ ] I have added tests that prove my fix is effective or that my feature works
- [ ] New and existing unit tests pass locally with my changes
```

### Review Process

1. **Automated Checks** - CI/CD pipeline runs
2. **Code Review** - At least one maintainer reviews
3. **Testing** - Reviewer tests functionality
4. **Approval** - Maintainer approves changes
5. **Merge** - Squash and merge to target branch

## 📏 Code Standards

### C# Coding Standards

#### Naming Conventions

```csharp
// Classes: PascalCase
public class DocumentProcessorService { }

// Methods: PascalCase
public async Task<ProcessingResult> ProcessDocumentAsync() { }

// Properties: PascalCase
public string DocumentTitle { get; set; }

// Private fields: _camelCase
private readonly ILogger<DocumentProcessor> _logger;

// Local variables: camelCase
var processingResult = await ProcessAsync();

// Constants: PascalCase
public const string DefaultEmbeddingModel = "all-MiniLM-L6-v2";
```

#### Code Organization

```csharp
// File header (optional)
// Copyright notice or license info

// Using statements (sorted)
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using RAGAdminPanel.Models;

namespace RAGAdminPanel.Services;

/// <summary>
/// Service for processing documents and extracting embeddings.
/// </summary>
public class DocumentProcessorService : IDocumentProcessorService
{
    // Private fields
    private readonly ILogger<DocumentProcessorService> _logger;
    
    // Constructor
    public DocumentProcessorService(ILogger<DocumentProcessorService> logger)
    {
        _logger = logger;
    }
    
    // Public methods
    public async Task<ProcessingResult> ProcessAsync() { }
    
    // Private methods
    private string ExtractText(string content) { }
}
```

#### Documentation Standards

```csharp
/// <summary>
/// Processes documents and generates embeddings for semantic search.
/// </summary>
/// <param name="file">The uploaded file to process</param>
/// <param name="options">Processing options including chunking parameters</param>
/// <param name="cancellationToken">Cancellation token for async operation</param>
/// <returns>Processing result with generated embeddings and metadata</returns>
/// <exception cref="DocumentProcessingException">Thrown when file format is not supported</exception>
/// <example>
/// <code>
/// var result = await processor.ProcessDocumentAsync(file, new ProcessingOptions
/// {
///     MaxChunkSize = 1000,
///     UseSmartChunking = true
/// });
/// </code>
/// </example>
public async Task<DocumentProcessingResult> ProcessDocumentAsync(
    IBrowserFile file,
    DocumentProcessingOptions? options = null,
    CancellationToken cancellationToken = default)
{
    // Implementation
}
```

### Performance Guidelines

#### Async/Await Best Practices

```csharp
// ✅ Good: Use ConfigureAwait(false) in libraries
var result = await SomeAsyncOperation().ConfigureAwait(false);

// ✅ Good: Use cancellation tokens
public async Task ProcessAsync(CancellationToken cancellationToken = default)
{
    await foreach (var item in GetItemsAsync(cancellationToken))
    {
        // Process item
    }
}

// ❌ Bad: Blocking async operations
var result = SomeAsyncOperation().Result; // Don't do this

// ❌ Bad: Fire-and-forget without error handling
_ = SomeAsyncOperation(); // Avoid this
```

#### Memory Management

```csharp
// ✅ Good: Dispose resources
using var stream = new MemoryStream();
using var reader = new StreamReader(stream);

// ✅ Good: Use memory-efficient patterns
public async Task ProcessLargeFileAsync(Stream fileStream)
{
    using var reader = new StreamReader(fileStream);
    await foreach (var line in ReadLinesAsync(reader))
    {
        // Process line by line
    }
}

// ❌ Bad: Loading entire file into memory
var allText = await File.ReadAllTextAsync(largefile); // Avoid for large files
```

## 🧪 Testing Requirements

### Test Structure

```
tests/
├── RAGSystem.UnitTests/           # Unit tests
│   ├── Services/
│   ├── Models/
│   └── Utilities/
├── RAGSystem.IntegrationTests/    # Integration tests
│   ├── API/
│   ├── Database/
│   └── Services/
└── RAGSystem.LoadTests/           # Performance tests
    ├── Scenarios/
    └── Reports/
```

### Unit Test Standards

```csharp
[TestClass]
public class DocumentProcessorServiceTests
{
    private Mock<ILogger<DocumentProcessorService>> _loggerMock;
    private Mock<ITextChunkingService> _chunkingMock;
    private DocumentProcessorService _service;

    [TestInitialize]
    public void Setup()
    {
        _loggerMock = new Mock<ILogger<DocumentProcessorService>>();
        _chunkingMock = new Mock<ITextChunkingService>();
        _service = new DocumentProcessorService(_loggerMock.Object, _chunkingMock.Object);
    }

    [TestMethod]
    public async Task ProcessDocumentAsync_ValidPdf_ReturnsSuccess()
    {
        // Arrange
        var pdfFile = CreateMockPdfFile();
        var expectedChunks = new List<TextChunk> { new() { Content = "Sample text" } };
        _chunkingMock.Setup(x => x.ChunkTextAsync(It.IsAny<string>()))
                    .ReturnsAsync(expectedChunks);

        // Act
        var result = await _service.ProcessDocumentAsync(pdfFile);

        // Assert
        Assert.IsTrue(result.Success);
        Assert.AreEqual(1, result.Document.Chunks.Count);
        _chunkingMock.Verify(x => x.ChunkTextAsync(It.IsAny<string>()), Times.Once);
    }

    [TestMethod]
    [DataRow("test.txt", "text/plain")]
    [DataRow("test.pdf", "application/pdf")]
    [DataRow("test.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    public async Task ProcessDocumentAsync_SupportedFormats_ProcessesSuccessfully(string fileName, string mimeType)
    {
        // Test implementation
    }
}
```

### Integration Test Standards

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
        using var scope = _factory.Services.CreateScope();
        var ragService = scope.ServiceProvider.GetRequiredService<IRAGService>();
        
        // Ingest test document
        await ragService.IngestTextAsync("Test Document", "This is test content about authentication.");

        // Act
        var response = await ragService.QueryAsync("How does authentication work?");

        // Assert
        Assert.IsNotNull(response);
        Assert.IsTrue(response.SearchResults.Results.Any());
        Assert.IsTrue(response.OverallConfidence > 0);
        Assert.IsFalse(string.IsNullOrEmpty(response.Response));
    }
}
```

### Test Coverage Requirements

- **Minimum Coverage**: 80% for new code
- **Critical Paths**: 95% coverage required
- **Service Layer**: All public methods must have tests
- **Edge Cases**: Error conditions and boundary values
- **Integration**: API endpoints and database operations

### Running Tests

```bash
# Run all tests
dotnet test

# Run with coverage
dotnet test --collect:"XPlat Code Coverage"

# Run specific test category
dotnet test --filter Category=Unit
dotnet test --filter Category=Integration

# Generate coverage report
reportgenerator -reports:"**/*.cobertura.xml" -targetdir:coverage -reporttypes:Html
```

## 📚 Documentation Guidelines

### Code Documentation

- **Public APIs**: XML documentation required
- **Complex Logic**: Inline comments explaining why, not what
- **Examples**: Provide usage examples for public methods
- **Architecture**: Update architecture docs for significant changes

### README Updates

Update README.md when adding:
- New features or capabilities
- Configuration options
- Dependencies
- Installation steps

### API Documentation

- **Endpoint Changes**: Update API.md
- **Request/Response**: Document all parameters and responses
- **Examples**: Provide realistic usage examples
- **Error Codes**: Document all possible error responses

## 🐛 Issue Reporting

### Bug Reports

Use the bug report template:

```markdown
**Describe the bug**
A clear and concise description of what the bug is.

**To Reproduce**
Steps to reproduce the behavior:
1. Go to '...'
2. Click on '....'
3. Scroll down to '....'
4. See error

**Expected behavior**
A clear and concise description of what you expected to happen.

**Screenshots**
If applicable, add screenshots to help explain your problem.

**Environment:**
 - OS: [e.g. Windows 11, Ubuntu 22.04]
 - .NET Version: [e.g. 9.0]
 - Database: [e.g. PostgreSQL 16.1]
 - Browser: [e.g. Chrome 119, Safari 17]

**Additional context**
Add any other context about the problem here.
```

### Feature Requests

Use the feature request template:

```markdown
**Is your feature request related to a problem? Please describe.**
A clear and concise description of what the problem is.

**Describe the solution you'd like**
A clear and concise description of what you want to happen.

**Describe alternatives you've considered**
A clear and concise description of any alternative solutions or features you've considered.

**Additional context**
Add any other context or screenshots about the feature request here.
```

## 🌟 Recognition

### Contributors

We recognize contributors through:
- GitHub contributor graphs
- Release notes acknowledgments
- Community highlights
- Maintainer invitations for significant contributors

### Types of Contributions

We value all types of contributions:
- **Code**: New features, bug fixes, improvements
- **Documentation**: Writing, editing, translating
- **Testing**: Writing tests, reporting bugs
- **Design**: UI/UX improvements, graphics
- **Community**: Helping others, organizing events

## 📞 Community

### Communication Channels

- **GitHub Issues**: Bug reports and feature requests
- **GitHub Discussions**: General questions and ideas
- **Pull Requests**: Code review and collaboration

### Getting Help

1. **Check Documentation**: README, docs/, and code comments
2. **Search Issues**: Look for existing solutions
3. **Ask Questions**: Create a GitHub Discussion
4. **Join Community**: Participate in code reviews and discussions

### Becoming a Maintainer

Regular contributors who demonstrate:
- Technical expertise
- Good judgment in code reviews
- Helpful community participation
- Commitment to project goals

May be invited to become maintainers with additional responsibilities:
- Reviewing and merging pull requests
- Triaging issues
- Helping guide project direction
- Mentoring new contributors

---

Thank you for contributing to the RAG System! Your efforts help make this project better for everyone. 🙏
