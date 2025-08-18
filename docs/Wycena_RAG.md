## Wycena i opis funkcjonalności – System RAG (Blazor Server, .NET 9)

Data: 2025-08-08 • Lokalizacja referencyjna: Kraków, PL

### 1) Executive summary
- **Charakter projektu**: Zaawansowany system Retrieval-Augmented Generation z admin panelem, wieloma providerami LLM i embeddingów, wektorową bazą (pgvector/HNSW), grafem wiedzy (Neo4j), multi‑tenant i multi‑bot (per tenant wiele chatbotów z odseparowaną konfiguracją i dokumentami).
- **Stan**: Produkcyjna architektura, kompletne moduły ingestii i wyszukiwania, streaming, panel zarządzania, testy jednostkowe/integracyjne (część) i rozbudowana konfiguracja.
- **Szacunkowy koszt odtworzenia (replacement cost)**: 350–900 tys. PLN netto.
- **Wartość rynkowa IP (kod + panel + integracje)**: 0,6–1,2 mln PLN (bez wdrożenia), 1,5–2,5 mln PLN z pakietem go‑to‑market i wsparciem 3–6 mies.

### 2) Zakres funkcjonalności
- **Ingestia i przetwarzanie dokumentów**
  - Chunked upload (wznawianie), inteligentny podział tekstu, ekstrakcja metadanych, automatyczne miniatury WebP (3 rozmiary), kompresja GZip dla treści tekstowych.
  - Obsługa wielu typów plików (PDF, DOCX, TXT, MD, HTML itd.) z normalizacją treści.

- **Wektorowy storage i wyszukiwanie (PostgreSQL + pgvector)**
  - Elastyczny wymiar embeddingów: `vector(1536)` + `embedding_dimension` z mechanizmem normalizacji/paddingu.
  - HNSW (ANN) z runtime tuningiem `ef_search` (SET LOCAL), konfigurowalne `m`, `ef_construction`.
  - Hybrydowe wyszukiwanie (semantic + full‑text), progi podobieństwa, filtry (typ pliku, tytuł, daty), reranking (semantic, LLM, Cohere, popularity, recency, combined).

- **Multi‑tenancy**
  - `TenantId` na encjach, globalne filtry EF Core, seeding „Default” tenant, selektor tenantów w UI.
  - Persistencja ustawień UI oraz historii czatu w PostgreSQL (jsonb) zamiast LocalStorage.

- **Multi‑chatbot per tenant**
  - Encje: `Bot`, `BotDocument`. Każdy bot ma własny `ConfigJson` (jsonb) i unikalne klucze (`PublicKey`, `SecretKey`).
  - Per‑bot konfiguracja RAG/LLM (m.in. provider/model/temperatura/tokeny/hybrid/reranking/filtry dokumentów).
  - Per‑bot routing zapytań (SignalR `ChatHub`) i filtrowanie wyników do przypiętych dokumentów (JOIN na `bot_documents`).

- **LLM i embedding providers**
  - OpenAI, Azure OpenAI, Google Gemini, Anthropic Claude, xAI Grok, Cohere, Ollama (lokalne), OpenRouter, „Custom OpenAI‑compatible” (dowolny endpoint: DeepSeek/Together/własne proxy).
  - UI z wyborem modeli (zaktualizowane m.in. GPT‑5, Gemini 2.5 Pro, Grok 4, Claude Sonnet 4.0/Opus 4.1, zestaw dla Ollama i OpenRouter). Dynamiczny fetch modeli dla OpenRouter (`/models`).
  - Per‑bot override dla LLM (BaseUrl/API Key/Model/Provider) – runtime tworzenie tymczasowego kernelu SK (OpenAI‑compatible) do generacji i streamingu.
  - Przygotowane pola per‑bot dla embeddings (Custom OpenAI‑compatible) – gotowe do rozszerzenia o dynamiczny klient.

- **Graf wiedzy (Neo4j)**
  - Dodawanie węzłów dokumentów/chunków, opcjonalne auto‑linkowanie relacji przez LLM podczas ingestii i z UI (batch/autolink).

- **UI (Blazor Server + MudBlazor)**
  - Strony: Dashboard, Dokumenty, Embeddings, Chat (markdown + streaming), Tenants, Bots (kompletny CRUD + preset konfiguracji + mini‑chat z chipami aktywnych filtrów), Settings (HNSW tuning, providerzy, healthcheck, demo data).
  - SignalR streaming w czacie i mini‑chacie bota.

- **Testy i jakość**
  - Testy jednostkowe dla kluczowych serwisów (rozszerzalne), orchestration tests dla RAGService (plan), streaming tests dla LLMService (plan), pokrycie kluczowych ścieżek.

### 3) Elementy innowacyjne i przewagi
- **Per‑bot OpenAI‑compatible overrides**: dynamiczny Kernel SK (model/BaseUrl/API Key) uruchamiany na żądanie – izolacja i elastyczność konfiguracji bota bez restartu systemu.
- **Dynamiczna lista modeli przez OpenRouter**: auto‑odświeżanie listy modeli z `/models` i możliwość wyboru w UI.
- **HNSW runtime tuning**: `SET LOCAL hnsw.ef_search` per zapytanie – najlepszy kompromis recall/latencja.
- **Filtracja wyników po przypiętych dokumentach do bota**: JOIN na `bot_documents` w wektorowym wyszukiwaniu.
- **Elastyczna normalizacja wymiarów embeddingów**: bezpieczne przechowywanie różnych modeli w jednej tabeli.
- **Multi‑tenant global filters**: spójność danych i izolacja najemców bez duplikowania instancji.
- **Streaming (SignalR) + Markdown w UI**: wysoki UX przy testowaniu i demonstracjach.

### 4) Architektura (wysoki poziom)
- Blazor Server (UI + backend w jednym procesie), warstwa serwisów (RAGService, SemanticSearchService, VectorStoreService, LLMService, DocumentProcessorService), persystencja EF Core (PostgreSQL, jsonb, pgvector), Neo4j dla grafu, SignalR dla czasu rzeczywistego.
- Konfiguracja scentralizowana (`RAGConfiguration`), per‑tenant filtry i per‑bot overrides.

### 5) Szacunki prac i koszty (Kraków)
- Nakład pracy (od zera, prod‑grade): ~9–15 PM (person‑months)
  - Backend core RAG + pgvector/HNSW: 3–4 PM
  - UI i panel konfiguracyjny + streaming + bots: 2–3 PM
  - Multitenancy + filtry globalne EF + selektor + seeding: 1–2 PM
  - Neo4j + autolinking: 1–2 PM
  - Integracje providerów LLM/embeddings (OpenAI, Azure, Gemini, Claude, xAI, Cohere, Ollama, OpenRouter, Custom OpenAI): 1–2 PM
  - Testy, obserwowalność, pipelines: 1–2 PM

- Stawki rynkowe (B2B, Kraków): 150–300 PLN/h (mid/senior, zespołowo 180–300 PLN/h)
- **Replacement cost**: 350–900 tys. PLN
- **Wartość rynkowa IP**: 0,6–1,2 mln PLN (kod), 1,5–2,5 mln PLN (z wdrożeniem i wsparciem 3–6 mies.)

### 6) Roadmapa (opcjonalne rozszerzenia)
- Per‑bot dynamiczny klient embeddings (Custom OpenAI‑compatible), per‑bot OpenRouter (BaseUrl/API Key) dla LLM i embeddings.
- Pełne testy E2E (latencja/recall) na dużym wolumenie, monitoring (Prometheus/Grafana, healthz), CI/CD.
- Zaawansowany reranking (ranking learning), profile inference (accuracy vs. speed), caching rozproszony (Redis), CDN do statyków.

### 7) Ryzyka i założenia
- Zmiany API providerów LLM/embeddings (modele, limity, ceny) – wymaga aktualizacji adapterów.
- Skalowanie HNSW/pgvector przy dużych wolumenach – konieczna obserwowalność i tuning parametrów.
- Bezpieczeństwo sekretów (API keys) – rekomendowane KMS/Secret Manager i szyfrowanie w DB.

### 8) Licencjonowanie i IP
- Kod własny + zależności OSS (zgodność licencji). Możliwa komercjalizacja modelu SaaS lub on‑prem.

### 9) TCO (utrzymanie miesięczne)
- Bugfix/aktualizacje dostawców, bezpieczeństwo, tuning HNSW, drobne rozwinięcia: 20–60 tys. PLN/mies.

---

### Załącznik A: „Jak wyeksportować do PDF”
- Opcja 1: Skopiuj ten plik do edytora (np. VS Code) i użyj „Export to PDF”.
- Opcja 2 (Pandoc):
  - Zainstaluj Pandoc i wkpn: `pandoc docs/Wycena_RAG.md -o docs/Wycena_RAG.pdf`
  - Z opcjonalnym motywem: `pandoc -V geometry:margin=2.5cm -V mainfont="Segoe UI" docs/Wycena_RAG.md -o docs/Wycena_RAG.pdf`


