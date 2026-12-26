# Weryfikacja projektu

[Instrukcja uruchomienia](START.md) · [Pomiary](RETRIEVAL.md) · [English overview](../README.md)

Polecenia poniżej zakładają katalog główny repozytorium i SDK .NET 11. Używaj osobnej bazy z danymi testowymi. Wywołania modeli czatu są oddzielone od testów lokalnych.

## Kompilacja i testy lokalne

`dotnet restore RAGAdminPanel.sln --locked-mode`

`dotnet build RAGAdminPanel.sln -c Release --no-restore -warnaserror`

`dotnet test tests/RAGAdminPanel.Tests -c Release --no-build --filter "Category!=Live&Category!=LegacyProvider&Category!=Neo4j&Category!=PostgreSQL"`

Lokalne przypadki obejmują między innymi rzeczywisty model ONNX, 400 powtarzalnych układów tekstu Unicode, odczyt TXT, Markdown, HTML, DOCX i PDF, łączenie wyników oraz ponowne liczenie miar. Pierwsza kompilacja może pobrać pliki modelu.

## Testy z PostgreSQL

Przygotuj pustą bazę testową z rozszerzeniami `vector` i `uuid-ossp`. Ustaw `RAG_DESIGN_CONNECTION` dla narzędzi EF i `RAG_TEST_DB` dla procesu testowego na tę samą bazę. Użyj narzędzia `dotnet-ef` w wersji 11 zgodnej z projektem.

`dotnet ef database update --project src/RAGAdminPanel --context RAGDbContext -c Release --no-build`

`dotnet ef migrations has-pending-model-changes --project src/RAGAdminPanel --context RAGDbContext -c Release --no-build`

`dotnet test tests/RAGAdminPanel.Tests -c Release --no-build --filter "Category!=Live&Category!=LegacyProvider&Category!=Neo4j"`

Bez `RAG_TEST_DB` przypadki PostgreSQL zostaną pominięte. [Scenariusze integracyjne](../tests/RAGAdminPanel.Tests/PostgresIndexTests.cs) zapisują dokumenty, odczytują je w nowych kontekstach i usuwają własne rekordy. Sprawdzają również ponowne indeksowanie, filtrowanie według asystenta i dokumentów, grupowanie powtarzających się tytułów oraz ocenę na podstawie zapisanych pozycji.

[Przypadki zapisu profilu](../tests/RAGAdminPanel.Tests/PostgresIndexTests.cs) sprawdzają równoczesny pierwszy zapis, starszą wersję formularza, utratę odpowiedzi po zatwierdzeniu transakcji i wycofanie przed zatwierdzeniem. W ostatnich dwóch sytuacjach drugi proces może już zapisać nowszą wersję. [Kod zapisu](../src/RAGAdminPanel/Services/SettingsService.cs) rozróżnia te sytuacje przez [stan transakcji PostgreSQL](https://www.postgresql.org/docs/17/functions-info.html).

## Testy z Neo4j

[Testy importu](../tests/RAGAdminPanel.Tests/GraphIndexTests.cs) używają rzeczywistego sterownika i jednorazowej, lokalnej bazy grafowej. Przygotuj pustą instancję testową z włączonym uwierzytelnianiem. Testy tworzą i usuwają własne węzły. Podaj adres Bolt na pętli zwrotnej z jawnym portem. Uruchom polecenia w nowym terminalu PowerShell 7 z katalogu repozytorium.

```powershell
try {
    $env:RAG_TEST_GRAPH_URI = Read-Host "Lokalny adres Bolt z portem"
    $env:RAG_TEST_GRAPH_USERNAME = Read-Host "Użytkownik testowy"
    $env:RAG_TEST_GRAPH_PASSWORD = Read-Host "Hasło" -MaskInput
    $env:RAG_TEST_GRAPH_DISPOSABLE = "1"
    dotnet test tests/RAGAdminPanel.Tests -c Release --no-build --filter "Category=Neo4j"
}
finally {
    Remove-Item Env:RAG_TEST_GRAPH_URI -ErrorAction SilentlyContinue
    Remove-Item Env:RAG_TEST_GRAPH_USERNAME -ErrorAction SilentlyContinue
    Remove-Item Env:RAG_TEST_GRAPH_PASSWORD -ErrorAction SilentlyContinue
    Remove-Item Env:RAG_TEST_GRAPH_DISPOSABLE -ErrorAction SilentlyContinue
}
```

Przypadki obejmują równoczesny import, powtórzenie operacji, zmianę podziału, zachowanie ręcznych dopisków, dwa zestawy danych o takich samych identyfikatorach w różnych organizacjach i przetwarzanie 257 fragmentów w kilku partiach. [Przewodnik po grafie](GRAPH.md) wyjaśnia, jak odczytać wynik w panelu.

## Testy przeglądarkowe

Wymagają Node.js 22 lub nowszego, npm, Playwright i zależności systemowych wybranych przeglądarek.

```sh
dotnet publish tools/FragmentLab -c Release --no-restore -o artifacts/lab
cd tests/browser
npm ci --ignore-scripts
npx playwright install chromium firefox webkit
npm test -- chromium firefox webkit
cd ../..
```

[Próba narzędzia do podziału](../tests/browser/passages.cjs) sprawdza zaznaczenia, polski i angielski interfejs, pliki UTF-8 z BOM i bez niego, edycję, klawiaturę, eksport oraz rekonstrukcję tekstu. Skrypt uruchamia własny serwer plików. Nie potrzebuje panelu ani bazy.

[Próba panelu](../tests/browser/panel.cjs) wymaga działającego lokalnego serwera w [profilu demo](START.md) z wyłączonym grafem. Przygotuj **pustą, jednorazową organizację testową**, inną niż ta zaznaczona po otwarciu strony. Ustaw `RAG_TEST_URL` na adres lokalny, `RAG_TEST_TENANT` na identyfikator testowej organizacji i `RAG_TEST_DISPOSABLE=1`. Z katalogu `tests/browser` uruchom `npm run test:panel -- panel chromium`. Wybierz inny silnik przez zamianę ostatniego argumentu na `firefox` albo `webkit`.

Przebieg dodaje trzy notatki, jeden pomiar i zapisuje wybór wagi w ustawieniach organizacji. Sprawdza też obsługę klawiaturą, powrót między sekcjami formularza oraz zmianę organizacji. Dla kolejnego przebiegu użyj nowej pustej organizacji. Raport znajdziesz w `artifacts/panel/retrieval.json`. [Przelicz go niezależnie](RETRIEVAL.md).

Testy mierzą szerokość strony i sprawdzają wybrane reguły WCAG A oraz AA za pomocą axe. Obejmują konkretne widoki i nie zastępują ręcznego audytu dostępności.

## Obliczenia w Pythonie

`python -B -m unittest discover -s eval -p "test_*.py"`

Skrypty używają wyłącznie biblioteki standardowej. Testy obejmują pozycje graniczne, brak trafień, duplikaty oraz raporty bez dowodów.

## Integracje opcjonalne

Kategoria `Live` nie wchodzi do opisanych przebiegów. Testy z prawdziwymi dostawcami mogą generować koszty. Wymagają jawnego włączenia `RUN_LIVE_TESTS=1`, wybrania `RAG_TEST_PROVIDER` jako `OpenAI` lub `Gemini` i osobnej konfiguracji modelu oraz dostępu. `RAG_TEST_SETTINGS` może wskazywać prywatny plik poza repozytorium.

Kategoria `LegacyProvider` oznacza starsze scenariusze z symulacją odpowiedzi lub niepełną konfiguracją dostawcy. Pozostają oznaczone jako pominięte do czasu zastąpienia próbami z rzeczywistym dostawcą. Nie wliczaj ich do potwierdzonego pokrycia.
