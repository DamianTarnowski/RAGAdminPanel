# Wcześniejszy opis przetwarzania zapytań

**Materiał archiwalny.** Obecne zasady podziału, filtrowania i rankingu opisano w [przewodniku po źródłach](SOURCE_RANGES.md).

### 1) Pre‑analysis (LLM Query Analysis / Rewrite)
- Wejście: zapytanie użytkownika; w trybie konwersacyjnym dodatkowo ostatnie 5 wiadomości użytkownika.
- Model: szybki model (domyślnie Google Gemini 2.5 Flash Lite; konfigurowalny w UI).
- Timeout: ~400–500 ms; fallback do oryginalnego zapytania, jeśli przekroczony lub błędny JSON.
- Wyjście (best‑effort JSON): `improvedQuery`, `entities`, `suggested_filters`, `need_graph_expansion`, `graph_hints`.

### 2) Retrieval (kandydaci)
Równolegle na `improvedQuery` (lub oryginale):
- Wektorowe (PostgreSQL + pgvector + HNSW). Similarity: `1 - (embedding <=> @query)`; runtime `hnsw.ef_search` per query.
- Pełnotekstowe (PostgreSQL FTS: `to_tsvector` + `plainto_tsquery` + `ts_rank_cd`). `fulltext_rank` zapisywany w metadanych.

### 3) Fuzja hybrydowa
- Normalizacja FT: min‑max do [0,1] z bieżącej listy.
- Recency boost: lekka składowa (maleje w horyzoncie ~1 roku).
- Jeden wynik na dokument (najlepszy reprezentant).
- Score: `α*semantic + (1-α)*fulltext_norm + recency_weight*recency` (domyślnie α≈0.7, recency_weight≈0.15).

### 4) Opcjonalna ekspansja grafowa
- Jeśli `need_graph_expansion == true` i są `entities` – wykonujemy krótkie, limitowane zapytanie Cypher (maxHops 1–3, limit 5–30, whitelist relacji).
- Wynik: streszczone fakty grafowe jako `SearchResultItem` typu Contextual, dołączane na początek.

### 5) Reranking
- Strategie: `Semantic`, `Popularity`, `Recency`, `Combined`, `LLM`, `Cohere`.
- LLM rerank: szybki model (domyślny Gemini Flash Lite), odrzucanie wyników poniżej progu (≈0.30), fallback w razie błędu.
- Wejście: top kandydaci po fuzji (rekomendowane N≈50).

### 6) Generacja odpowiedzi
- Wejście: wyniki po reranku + (opcjonalnie) fakty grafowe; w trybie konwersacyjnym także historia.
- Wyjście: odpowiedź + confidence + źródła + follow‑up (3) + metryki; streaming obsługiwany.

### 7) Ingest metadanych
- Podczas ingestu dokumentu: `summary`, `keyPoints`, `topics`, `tags` → `Document.Metadata`.
- Embeddingi: `vector(1536)` (pad/trim), oryginalny wymiar w `embedding_dimension`.

### 8) Konfiguracja / UI
- Ustawienia: provider embeddingów/LLM, reranking (Semantic/LLM/Cohere).
- Szybki model analizy/reranku: Gemini Flash Lite / Flash lub OpenAI gpt‑5‑nano / 4o‑mini (checkbox „używaj jako domyślnego”).

### 9) Domyślne parametry
- Pre‑analysis timeout: 400–500 ms.
- Hybrid: α≈0.7, recency_weight≈0.15.
- Rerank LLM: próg odrzucania ≈0.30; N kandydatów ≈50.
- Graph: maxHops 1–3, limit 5–30; opcjonalne i nieblokujące.

### 10) Observability (plan)
- OpenTelemetry (trace: embed → search → rerank → LLM), recall@k, nDCG@k, latency breakdown.

Notatka: stan odpowiada implementacji po dodaniu FTS, normalizacji i fuzji hybrydowej, LLM rewrite, opcjonalnej ekspansji grafowej i LLM‑rerank. Następne kroki: spięcie wyboru modelu z backendem, przełącznik RRF/MMR, whitelist szablonów Cypher, ewaluacja jakości.




