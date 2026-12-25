# LLM Overview – Jak działa ten RAG (skrót do „wklejenia” innemu LLM)

**Materiał archiwalny.** Ta notatka opisuje wcześniejszy etap projektu. Zobacz [aktualną dokumentację](README.md) i [zakres weryfikacji](TESTS.md).

## Kontekst
- System: .NET 9 + Blazor Server, PostgreSQL + pgvector, Semantic Kernel
- Indeks: `document_embeddings(embedding vector(1536), embedding_dimension int, embedding_model text)` z HNSW
- Preferencje embeddera per‑tenant: `UiSettings` (JSONB) → `SettingsService.GetEmbeddingPreferencesAsync()`
- Override per dokument: `embeddingProviderOverride` w metadanych dokumentu

## Pipeline (wysoki poziom)
1) Ingest
- Upload → `DocumentProcessorService`: ekstrakcja tekstu (PDF/DOCX/TXT/MD/HTML), chunking (smart lub fixed)
- Wybór providera embeddingów: override dokumentu > preferencja tenanta > default z konfiguracji
- Generowanie embeddingów; jeżeli wymiar >1536 (np. 3072), przycinamy do 1536; zapis do `vector(1536)` + oryginalny wymiar do `embedding_dimension`
- Zapis dokumentu i embeddingów do PostgreSQL (HNSW na kolumnie `embedding`)

2) Retrieval
- `SemanticSearchService` tworzy embedding zapytania używając preferencji tenanta i wykonuje similarity search (HNSW)
- Tryb hybrydowy: łączy semantic + pełnotekst (FTS) z wagami (Weighted lub RRF), z recency boostem
- Opcjonalny reranking: Semantic/LLM/Cohere/Popularity/Recency/Combined

3) Generacja
- `LLMService` buduje prompt z kontekstu wyników i historii; generuje odpowiedź, ocenia confidence i follow-upy
- Obsługuje tryb konwersacyjny (streaming chunkami)

## Preferencje i runtime (ważne)
- Ustawienia w `Settings.razor` zapisują się do `UiSettings` (DB). `SettingsHub` (SignalR) wysyła `SettingsUpdated` → dashboard przeładowuje się automatycznie.
- Dashboard i test „Generuj embedding” używają preferencji tenanta (nie tylko DI z `Program.cs`).

## Kluczowe pliki
- `src/RAGAdminPanel/Services/DocumentProcessorService.cs` – ingest, wybór providera i generacja embeddingów
- `src/RAGAdminPanel/Services/SemanticSearchService.cs` – embedding zapytania i wyszukiwanie
- `src/RAGAdminPanel/Services/LLMService.cs` – generacja odpowiedzi, prompt, follow-upy
- `src/RAGAdminPanel/Services/SettingsService.cs` + `Services/SettingsHub.cs` – zapisywanie i broadcast ustawień
- `src/RAGAdminPanel/Pages/Settings.razor` – UI do konfiguracji
- `src/RAGAdminPanel/Pages/Index.razor` – dashboard, test embeddingów

## OpenAI (wymiary)
- Dla `text-embedding-3-*` wymuszamy `dimensions: 1536` w requestach; storage ma zawsze `vector(1536)`.

## Co podać innemu LLM
- Podaj ten plik (LLM_OVERVIEW.md) lub `README.md` + linki do `docs/*` – to wystarczy, by zrozumieć koncepcję i integrację.



