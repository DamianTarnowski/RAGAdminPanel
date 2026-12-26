# Start lokalny

[English introduction](../README.md) · [Polskie wprowadzenie](../README.pl.md) · [Testy](TESTS.md)

Repozytorium zawiera dwa niezależne interfejsy. Narzędzie do podziału tekstu nie potrzebuje panelu. Oba korzystają z tej samej [biblioteki C#](../src/RAGAdminPanel.Fragments).

## Tylko przeglądarka

Zainstaluj SDK .NET 11. Poniższe dwa polecenia pobierają wersję zawierającą narzędzie i przechodzą do jej katalogu. Pomiń je, jeśli masz już tę wersję kodu.

`git clone --branch codex/portfolio https://github.com/DamianTarnowski/RAGAdminPanel.git`

`cd RAGAdminPanel`

W katalogu głównym projektu uruchom polecenie.

`dotnet run --project tools/FragmentLab --launch-profile demo`

[Polski](http://localhost:51842/?lang=pl) · [English](http://localhost:51842/?lang=en)

Pierwsza kompilacja pobiera pakiety NuGet. Po załadowaniu klienta Blazor WebAssembly plik jest odczytywany w pamięci karty. Przyciski **PL** i **EN** zmieniają język interfejsu oraz wbudowanego przykładu. Własny tekst zostaje bez zmian.

- Otwórz jeden plik TXT lub MD w UTF-8 do 192 KiB lub wybierz **Edytuj tekst** i wklej własną treść. W obu przypadkach obowiązuje limit 60 000 jednostek UTF-16.
- W edytorze zatwierdź tekst skrótem `Ctrl+Enter` lub `Cmd+Enter`. Klawisz `Escape` anuluje zmiany.
- Użyj suwaków i numerów fragmentów. Przy dłuższym tekście dodatkowy suwak pozwala przejść od razu do wybranego fragmentu.
- **Pobierz JSON** zapisuje też treść źródła. Traktuj eksport tak samo jak oryginalny plik.

## Panel z PostgreSQL

Panel działa na serwerze i przechowuje dokumenty w bazie. Do pierwszej próby wybierz pustą bazę przeznaczoną do pracy deweloperskiej. Weryfikacja obejmowała PostgreSQL 17 z pgvector 0.8.2 i rozszerzeniem `uuid-ossp`. Użytkownik bazy musi móc zastosować migracje. Jeśli nie może instalować rozszerzeń, przygotuj je przed uruchomieniem.

Zbuduj rozwiązanie w katalogu głównym projektu. SmartComponents dostarcza lokalny model BGE Micro v2 i słownik. Pierwsza kompilacja panelu może pobrać te pliki z Hugging Face. Samo narzędzie przeglądarkowe ich nie potrzebuje.

`dotnet restore RAGAdminPanel.sln --locked-mode`

`dotnet build RAGAdminPanel.sln -c Release --no-restore`

Ustaw połączenie dla jednej sesji terminala. W PowerShell 7 otwórz nową kartę i wykonaj poniższe polecenia. Wprowadź połączenie do własnej bazy po wyświetleniu pytania. Polecenia w historii terminala pozostaną bez jego wartości.

```powershell
$panel = "src/RAGAdminPanel"
try {
    $env:RAG__PostgreSQL__ConnectionString = Read-Host "Połączenie PostgreSQL" -MaskInput
    dotnet run --project $panel -c Release --no-build --launch-profile demo
}
finally {
    Remove-Item Env:RAG__PostgreSQL__ConnectionString -ErrorAction SilentlyContinue
}
```

W Bash możesz skorzystać z podpowiedzi bez wyświetlania wpisywanej wartości. Nawiasy ograniczają czas życia zmiennej do tego uruchomienia.

```bash
(
  read -r -s -p "Połączenie PostgreSQL " RAG__PostgreSQL__ConnectionString
  printf '\n'
  export RAG__PostgreSQL__ConnectionString
  dotnet run --project src/RAGAdminPanel -c Release --no-build --launch-profile demo
)
```

[Otwórz panel na porcie 51843](http://localhost:51843). [Profil demo](../src/RAGAdminPanel/Properties/launchSettings.json) włącza lokalny model wektorowy, ranking semantyczny i wyłącza połączenie z Neo4j. Oddzielny [przewodnik po konfiguracji](CONFIGURATION.md) pokazuje, jak zapamiętać ustawienie w magazynie deweloperskim .NET.

Przy starcie panel sprawdza połączenie i stosuje migracje. Przed aktualizacją istniejącej bazy wykonaj jej kopię. Stare fragmenty pozostają bez pozycji do ponownego przetworzenia źródła. [Fabryka narzędzi EF](../src/RAGAdminPanel/Data/DesignTimeRagContextFactory.cs) używa osobnej zmiennej `RAG_DESIGN_CONNECTION`. Generowanie migracji nie uruchamia panelu.

## Pierwsza próba w panelu

1. Sprawdź wybraną organizację. Kliknij **Dodaj notatkę**, następnie **Wstaw przykład** i **Zapisz w bibliotece**. Wektory lokalne możesz włączyć dla tej notatki. Bez nich wyszukiwanie tekstowe nadal działa.
2. Wpisz `deszczomierz` w wyszukiwarce biblioteki i otwórz znaleziony fragment. **Kopiuj ID** przyda się przy przygotowywaniu własnych pytań.
3. Na stronie **Dokumenty** wybierz plik oraz **Porównaj podział**. Podgląd nie zapisuje dokumentu i nie wywołuje modelu. Osobna akcja **Importuj do biblioteki** korzysta z widocznych ustawień, w tym z zaznaczonej obsługi wektorów i grafu.
4. Przy zaimportowanym dokumencie otwórz listę fragmentów i wybierz **Podgląd**. Panel sprawdzi, czy zaznaczenie odpowiada treści w bazie.
5. Otwórz **Ocena wyszukiwania**. Zacznij od próby po tytułach, potem przejdź do [własnych pytań](RETRIEVAL.md).

Do podstawowej próby nie potrzebujesz połączenia z grafem. [Instrukcja Neo4j](GRAPH.md) pokazuje osobny wariant uruchomienia. Test połączenia z usługą zewnętrzną lub wywołanie modelu może wiązać się z opłatą. Używaj panelu lokalnie, wyłącznie w zaufanym środowisku.
