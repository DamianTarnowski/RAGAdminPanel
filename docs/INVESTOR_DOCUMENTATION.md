# Dokumentacja Inwestorska: Platforma RAGAdminPanel

## 1. Streszczenie Biznesowe

**Wprowadzenie**

RAGAdminPanel to zaawansowana, gotowa do wdrożenia platforma klasy enterprise, przeznaczona do budowy, zarządzania i skalowania inteligentnych asystentów AI opartych o architekturę RAG (Retrieval-Augmented Generation). Nasze rozwiązanie umożliwia organizacjom bezpieczne połączenie potężnych modeli językowych (LLM) z ich własnymi, prywatnymi bazami wiedzy, tworząc wyspecjalizowane i precyzyjne narzędzia AI, które rozumieją unikalny kontekst biznesowy.

**Problem**

Standardowe modele LLM, mimo swoich imponujących zdolności, nie posiadają wiedzy o wewnętrznych danych, dokumentach czy procesach specyficznych dla danej firmy. Prowadzi to do generowania nieprecyzyjnych lub niekompletnych odpowiedzi, co stanowi barierę dla ich adopcji w kluczowych obszarach biznesowych. Firmy potrzebują rozwiązania, które pozwoli im wykorzystać potencjał AI w sposób bezpieczny, kontrolowany i w pełni zintegrowany z ich zasobami informacyjnymi.

**Rozwiązanie: RAGAdminPanel**

Nasza platforma stanowi kompleksowe rozwiązanie tego problemu. RAGAdminPanel to nie tylko zbiór narzędzi, ale zintegrowany system z panelem administracyjnym, który zarządza całym cyklem życia asystenta AI: od wgrania dokumentów, przez ich przetwarzanie, aż po udostępnienie interfejsu konwersacyjnego i ewaluację jakości odpowiedzi.

**Kluczowe Atuty Platformy**

*   **Architektura Multi-tenant:** Bezpieczna obsługa wielu klientów lub działów w ramach jednej instancji, z pełną izolacją danych.
*   **Modułowość i Elastyczność (Pluggable AI):** Unikalna zdolność do dynamicznego przełączania się między różnymi dostawcami modeli LLM i embeddingów (m.in. OpenAI, Azure, Cohere, Google Gemini, a także lokalne modele przez Ollama), co eliminuje uzależnienie od jednego dostawcy i pozwala na optymalizację kosztów.
*   **Zaawansowany Potok RAG:** Wykorzystanie hybrydowego wyszukiwania (semantycznego i słów kluczowych), re-rankingu wyników dla zwiększenia trafności oraz rozszerzania kontekstu zapytania przy użyciu grafowej bazy danych (Knowledge Graph), co znacząco podnosi jakość generowanych odpowiedzi.
*   **Kompleksowy Panel Administracyjny:** Intuicyjny interfejs webowy (oparty o technologię Blazor) do zarządzania botami, dokumentami, najemcami (tenantami), konfiguracją oraz do prowadzenia testów i ewaluacji.
*   **Gotowość na Skalowanie:** Architektura oparta na konteneryzacji (Docker) zapewnia łatwe wdrożenie, skalowalność i utrzymanie zarówno w środowiskach chmurowych, jak i on-premise.

**Rynek Docelowy**

Platforma jest skierowana do średnich i dużych przedsiębiorstw z dowolnej branży, które chcą wdrożyć wewnętrzne systemy AI do automatyzacji obsługi klienta, tworzenia zaawansowanych wyszukiwarek wiedzy dla pracowników, analizy dokumentacji technicznej, prawnej czy finansowej.

**Wizja i Potencjał**

RAGAdminPanel ma na celu stać się standardem w dziedzinie budowy korporacyjnych asystentów AI. Plan rozwoju (roadmap) zakłada dalszą rozbudowę o nowe integracje, zaawansowane narzędzia analityczne i ewaluacyjne oraz proaktywne mechanizmy zarządzania wiedzą, co otwiera drogę do dalszej komercjalizacji i zdobycia pozycji lidera na rynku.

---

## 2. Szczegółowa Specyfikacja Techniczna

**Architektura Systemu**

Platforma została zaprojektowana w nowoczesnej, modułowej architekturze, składającej się z następujących komponentów:

*   **Aplikacja Frontendowa:** Interaktywny panel administracyjny zbudowany w technologii **Blazor Web App**. Zapewnia bogaty interfejs użytkownika do zarządzania wszystkimi aspektami systemu bez potrzeby ingerencji w kod.
*   **Aplikacja Backendowa:** Rdzeń systemu oparty na **.NET 9 (C#)**, który wystawia REST API i obsługuje całą logikę biznesową, w tym uwierzytelnianie, zarządzanie danymi i orkiestrację potoku RAG.
*   **Warstwa Danych:**
    *   **Baza Relacyjna (PostgreSQL):** Służy do przechowywania metadanych, konfiguracji botów, informacji o najemcach, historii rozmów i innych danych strukturalnych.
    *   **Baza Wektorowa (PGvector):** Rozszerzenie dla PostgreSQL, wykorzystywane do przechowywania i efektywnego przeszukiwania wektorowych reprezentacji dokumentów (embeddingów), co jest podstawą wyszukiwania semantycznego.
    *   **Baza Grafowa (Neo4j):** Używana do budowy grafu wiedzy (Knowledge Graph) na podstawie relacji i encji wyodrębnionych z dokumentów. Służy do zaawansowanego rozszerzania kontekstu zapytania, co pozwala na udzielanie bardziej kompletnych odpowiedzi.
*   **Konteneryzacja:** Całość systemu jest zarządzana przez **Docker Compose**, co umożliwia łatwe uruchomienie, konfigurację i skalowanie poszczególnych usług (backend, frontend, bazy danych).

**Stos Technologiczny**

*   **Backend:** .NET 9, ASP.NET Core, Entity Framework Core
*   **Frontend:** Blazor Web App
*   **Bazy Danych:** PostgreSQL (z PGvector), Neo4j
*   **Integracje z Modelami AI:**
    *   **Embeddingi:** OpenAI, Azure OpenAI, Google Gemini, Cohere, Ollama (modele lokalne)
    *   **Modele LLM:** OpenAI, Azure OpenAI, Claude (przez Anthropic), Ollama
    *   **Re-ranking:** Cohere, modele LLM
*   **Wdrożenie i Skalowanie:** Docker

**Potok Przetwarzania Danych (RAG Pipeline)**

Proces od zapytania użytkownika do wygenerowania odpowiedzi jest realizowany przez wysoce zaawansowany i wieloetapowy potok, który dynamicznie adaptuje swoje działanie w celu maksymalizacji trafności i jakości. Każde zapytanie jest orkiestrowane w czasie rzeczywistym, z uwzględnieniem konfiguracji globalnej oraz ustawień specyficznych dla danego bota.

1.  **Faza 0: Wstępna Analiza i Optymalizacja Zapytania.** Zanim rozpocznie się właściwe wyszukiwanie, zapytanie użytkownika jest poddawane analizie przez model LLM. Celem jest jego ewentualne przeformułowanie dla większej precyzji, identyfikacja kluczowych encji oraz określenie, czy do udzielenia odpowiedzi może być przydatny kontekst z grafu wiedzy.

2.  **Faza 1: Wyszukiwanie Hybrydowe i Re-ranking.** Zoptymalizowane zapytanie jest używane do przeszukania bazy wiedzy. System stosuje strategię **wyszukiwania hybrydowego**, łącząc precyzję wyszukiwania semantycznego (wektorowego) z trafnością wyszukiwania słów kluczowych (full-text search). Wyniki są następnie poddawane procesowi **re-rankingu** przy użyciu zaawansowanych modeli (np. Cohere lub innego LLM), aby na czoło listy trafiły najbardziej relewantne fragmenty.

3.  **Faza 2: Warunkowe Wzbogacanie Kontekstu z Grafu Wiedzy.** Jeśli Faza 0 zasygnalizowała taką potrzebę, system odpytuje grafową bazę danych (Neo4j) o relacje między zidentyfikowanymi encjami. Pozyskane w ten sposób dodatkowe fakty i powiązania są dołączane do kontekstu, co pozwala na udzielenie odpowiedzi uwzględniającej złożone zależności, niewidoczne w pojedynczych fragmentach tekstu.

4.  **Faza 3: Generowanie Odpowiedzi.** Precyzyjnie wyselekcjonowany i wzbogacony kontekst, wraz z oryginalnym zapytaniem, jest przekazywany do docelowego modelu LLM (np. GPT-4, Gemini), który generuje płynną, spójną i merytoryczną odpowiedź, bazując na dostarczonych informacjach.

5.  **Faza 4: Wzbogacanie i Ocena (Post-processing).** Wygenerowana odpowiedź może zostać poddana dalszej obróbce:
    *   **Generowanie Pytań Uzupełniających:** System może zaproponować kolejne logiczne pytania, prowadząc użytkownika do głębszego zrozumienia tematu.
    *   **Automatyczna Ocena Jakości:** Odpowiedź jest oceniana przez model LLM pod kątem jej zgodności z dostarczonymi źródłami, co stanowi wewnętrzny mechanizm kontroli jakości.

6.  **Faza 5: Inteligentne Sugestie.** W przypadku, gdy system oceni, że pewność odpowiedzi jest niska, może on wygenerować dla użytkownika sugestie, jak inaczej sformułować pytanie, aby w przyszłości uzyskać lepsze rezultaty.

**Zarządzanie i Ewaluacja**

Platforma oferuje wbudowane narzędzia do oceny jakości działania systemu (oparte m.in. o framework Ragas), co pozwala na ciągłe monitorowanie i ulepszanie wydajności poszczególnych botów. Panel administracyjny centralizuje zarządzanie wszystkimi zasobami, co znacząco obniża próg wejścia i koszty utrzymania systemu.
