# 🗺️ RAG ROADMAP — Jak zbudować najlepszy RAG na świecie

**Materiał archiwalny.** Ta notatka opisuje wcześniejszy etap projektu. Zobacz [aktualną dokumentację](README.md) i [zakres weryfikacji](TESTS.md).

## 🎯 Wizja i zasady
- **Fakty ponad halucynacje**: twarde ugruntowanie odpowiedzi, jawne źródła, śladowanie wpływu kontekstu.
- **Szybkość i koszt**: < 1.5 s P95 dla zapytań „zimnych”, < 800 ms P95 dla „gorących”; $ optymalizacja tokenów.
- **Jakość mierzalna**: stałe benchmarki (BEIR/MTEB + golden set), telemetry LLM-as-judge, A/B.
- **Modularność**: wymienne providery LLM/embedding/rerank, bezbolesne migracje.
- **Bezpieczeństwo**: PII, RBAC, szyfrowanie, audyt, compliance.

## ⭐ North Star Metrics
- **Answer Faithfulness** (LLM-as-judge) ≥ 0.9
- **Citations Coverage** ≥ 0.95 (każde twierdzenie ma źródło)
- **Retrieval nDCG@10 / Recall@50**: +10–20% vs. baseline
- **Latency P95**: < 1.5 s (zimne), < 800 ms (gorące)
- **Cost / 1k zapytań**: redukcja o 30–50% przy utrzymaniu jakości

## 🛣️ Horyzonty

### 0–4 tygodnie (Short-term)
- Retrieval i pgvector
  - HNSW tuning (ef_construction, m; runtime ef_search) i IVFFlat/IVFPQ (jeśli adekwatne do rozmiaru/latency).
  - Hybrid (semantic + BM25) z wagami per domena; MMR, MaxSim, filtrowanie duplikatów.
  - Profilowany chunking: layout-aware (PDF: nagłówki, spisy, tabele), semantyczny (zdania/akapit), dynamiczny overlap.
- Reranking
  - Domyślnie Cohere `rerank-v3.5` (cross-encoder) + LLM rerank (z uzasadnieniami) jako opcja premium; fallback do semantic.
  - Distillation: etykiety LLM użyte do trenowania lekkiego rerankera (local cross-encoder).
- Generowanie i ugruntowanie
  - Twarde cytowania: przypisy inline [1][2] z linkami do chunków; penalizacja zdań bez źródeł.
  - JSON schema outputs (Semantic Kernel) + walidacja; odpowiedzi strumieniowane w UI.
- Neo4j
  - Ekstrakcja encji/relacji (LLM + reguły), `MERGE` z deduplikacją, podstawowy schemat (Document, Chunk, Entity, RELATES_TO, CITES).
- Personalizacja
  - Profile użytkowników (preferencje, domeny, historia), lightweight „user embedding”.
- Operacje/UX
  - „Testuj połączenia” (gotowe), więcej health-checków, pełniejszy telemetry (czas, cache hit). Streaming w Blazor.
  - Per‑bot: dokończyć dynamiczne embeddings (Custom OpenAI‑compatible) – klient HTTP i override w SemanticSearchService.
  - OpenRouter per‑bot: BaseUrl/API Key + auto‑lista modeli w `Bots.razor`.
  - Presety jakości: „Accurate/Fast/Long” – rozbudowa i zapis do JSON z walidacją zakresów.

### 1–3 miesiące (Mid-term)
- Multimodal
  - Obrazy/diagramy (OCR, Vision LLM), audio (ASR) → tekst + embedding multimodalny; miniatury/preview.
- Indeksowanie na poziomie jakości
  - „Quality gates” w ingestion: heurystyki + klasyfikatory jakości, filtrowanie szumu, auto-merge małych chunków.
- Caching i koszty
  - Query cache (semantic hash + paraphrase-robust), response cache; token compression (LLMLingua/summary-of-summary).
  - CDN do blobów; cache na poziomie chunk highlights; hydracja pamięci podręcznej po deployu.
- Ewaluacja
  - Zestawy gold dla domen, BEIR/MTEB, syntetyczne QA pary; panel porównań A/B, analityka błędów (drill-down do chunków).
- Skalowanie
  - Read replicas, PgBouncer, partycjonowanie tabel embeddingów, rotacja indeksów; multi-tenant izolacja schematów.
  - Federacja wielu store (opcjonalnie): broker zapytań (przejście do sekcji Long‑term jeśli potrzebne wcześniej).
- Bezpieczeństwo
  - Szyfrowanie AES-256 at-rest dla blobów i wrażliwych metadanych; RBAC w UI; maskowanie PII w promptach i logach.
  - Secret management (Key Vault/Secrets Manager), rotacja kluczy API; polityki dostępu per‑tenant/bot.

### 6–12 miesięcy (Long-term)
- Agentic RAG
  - Wielo-krokowe agenty: dekompozycja zapytań, plan → retrieve → act → reflect → answer.
  - Narzędzia: web/browse, code exec sandbox, tabelaryczne zapytania (DuckDB/SQL-on-CSV), graf (Cypher planner).
- Active Learning
  - Pętle zwrotne: feedback użytkownika, kliknięcia i sukcesy odpowiedzi → retraining rerankera, adaptacyjne progi.
- Ujednolicone API/SDK
  - Klienty .NET/TS/Python, kontrakty stabilne, batch/offline pipeline, webhooki.
- Federated / multi-store
  - Hybryda: pgvector + specjalistyczny wektorowy (np. Qdrant/Weaviate) dla ogromnych kolekcji; broker zapytań.
  - Cross‑tenant sharing z izolacją poziomu dokumentów (opcjonalnie, regulatory‑aware).

## 🔍 Retrieval Excellence (szczegóły)
- Chunking
  - Heurystyki layoutu (TOC, nagłówki H1–H3), detekcja tabel, podpisów, kodu; dynamiczny overlap zależny od gęstości informacji.
- Negative mining & hard negatives
  - W treningu lokalnego rerankera; generowanie trudnych negatywów przez LLM.
- Hybrid i MMR
  - BM25 (tsvector) + wektorowe, MMR (λ tunowalne), de-dupe semantyczne na poziomie zdań.
- Query rewrite
  - LLM „query understanding”: ekspansja słów kluczowych, normalizacja i pytania pomocnicze.

## 🗄️ Indeksowanie i storage
- Pgvector
  - HNSW param tuning (m, ef_construction, runtime ef_search), ANALYZE, vacuum, monitorowanie rozmiaru indeksów.
- Adaptacja wymiarów (zrobione)
  - Normalizacja storage do `VECTOR(1536)` + `embedding_dimension`; UI i serwisy wspierają 384/768/1536.
- Deduplikacja
  - Hash treści/TF-IDF + locality-sensitive hashing (opcjonalnie) przed embeddingiem.

## 🎯 Reranking
- Cross-encoder (Cohere) jako baseline jakości; LLM-rationale rerank dla explainability.
- Distillation → mały lokalny reranker (ONNX) do tanich zapytań.
- Listwise objectives (nDCG) i pairwise margin; agregacja źródeł na poziomie dokumentu.

## 🧠 Generowanie
- Prompt templating (Semantic Kernel), grounding: twarde cytaty, penalizacja „no-source” zdań.
- JSON schema i funkcje: narzędzia do strukturalnych odpowiedzi (tabele, checklisty, YAML/JSON), walidacja.
- Rewriting do stylów (concise/informative/technical) z kontrolą długości.

## 🕸️ Graf wiedzy (Neo4j)
- Schemat: `(Document)-[:HAS_CHUNK]->(Chunk)`, `(Chunk)-[:MENTIONS]->(Entity{name, type})`, `(Entity)-[:RELATED]->(Entity)`.
- Cypher pipelines: candidate expansion z grafu (2-hop), rerank vs. text; metryki spójności grafu (stopień, klasteryzacja).
- Konsolidacja encji (synonimy, aliasy, lematyzacja), walidacja typów relacji.

## 👤 Personalizacja i pamięć
- User profile embedding + wagi domen; pamięć konwersacji (krótkoterminowa/średnioterminowa) z kompresją kontekstu.
- Prywatność: per-user store, granularne uprawnienia, anonimizacja.

## 💸 Koszt i wydajność
- Cache: query/result/embedding; reguły re-embedowania (drift detection).
- Token reduction: context window pruning, sekcje TL;DR, semantyczne streszczenia chunków.
- Async prefetch i równoległość (chunkowanie, wektory, graf); backpressure.

## 🧪 Ewaluacja i jakość
- Benchmarks: BEIR/MTEB na wybranych zestawach; golden set z etykietami.
- LLM-as-judge z własnym rubrykatorem (faithfulness, coverage, usefulness, style) i walidacja statystyczna.
- A/B w UI (Blazor) — przełączanie strategii per-user session.

## 🔭 Observability
- OpenTelemetry: trace całej ścieżki (embed → search → rerank → LLM), korelacja z kosztami/tokenami.
- Metryki: hit rate cache, recall@k, nDCG@k, latency breakdown, błędy per provider.

## 🔐 Bezpieczeństwo
- Szyfrowanie AES-256 at-rest (blob/metadane), w transporcie (TLS), Secrets (KeyVault/Secrets Manager).
- PII redaction, prompt shielding, content filters; RBAC w UI/Graph.

## 🧩 Integracje i tryby lokalne
- Lokalny tryb (Ollama/llama.cpp) jako fallback; wybór providera przez ENV i UI.
- SDK i kontrakty API: .NET + TypeScript; batch/offline endpoints.

## ✅ Mapowanie na aktualny kod
- `ISemanticSearchService` — dopełnić: hybrid + MMR + rozbudowany rerank (LLM/Cohere gotowe, dodać distillation i listwise).
- `IRAGService` — wzmocnić grounding/citations i streaming; quality assessment + telemetry.
- `IGraphDatabaseService` — ekstrakcja encji/relacji, konsolidacja, pipelines Cypher.
- UI (`Embeddings`, `Testing`, `Graph`, `Settings`) — A/B, streaming, feedback loop, metryki w panelu.

## 📅 Milestones (skrót)
1. Tydzień 1–2: HNSW/Hybrid/MMR + cytowania + streaming + health/telemetry.
2. Tydzień 3–4: Cohere baseline + LLM rerank rationale + graf: entity/relacje + personalizacja (MVP).
3. Miesiąc 2: Distillation rerankera + multimodal ingestion + query rewrite + A/B + cache.
4. Miesiąc 3+: Agentic RAG + federacja store + pełne benchmarki i auto-tuning.
