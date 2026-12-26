# Od dokumentu do grafu

[Uruchomienie panelu](START.md) · [Konfiguracja](CONFIGURATION.md) · [Testy](TESTS.md)

Poniżej widać trzy krótkie notatki ze stacji terenowej. Jedną z nich podzielono na dwa fragmenty. W grafie powstały trzy węzły dokumentów, cztery węzły fragmentów i cztery relacje `CONTAINS`.

![Widok grafu. Wybrany dziennik pomiarów ma dwa fragmenty, których zakresy częściowo się pokrywają.](images/graph.png)

[Zobacz ten widok na ekranie o szerokości 320 px](images/graph-mobile.png)

## Co oznaczają dwa zielone paski

Na ilustracji wybrano **Poziom rzeki · poniedziałek**. Pierwszy fragment obejmuje pozycje 1–830. Drugi obejmuje pozycje 631–1330. Łącznie mają 200 wspólnych jednostek UTF-16. Oba prowadzą do tego samego dokumentu. Pasek pokazuje położenie fragmentu w oryginale. Widok rozpoczyna numerację od 1, a [zapis w bazie](SOURCE_RANGES.md) przechowuje początek od zera i koniec wyłączny.

W polu **Szukaj w tytułach** wpisz część nazwy. Klawiszem Tab przejdź do wybranego tytułu i naciśnij Enter. Rozwiń **Identyfikatory**, aby porównać węzły ze źródłem. Lista pokazuje do 30 najnowszych dokumentów i podglądy do 12 fragmentów dla każdego z nich. Tekst podglądu może być skrócony. Gdy pozycja nie zgadza się z tekstem, importer pozostawia ją pustą.

## Włączenie grafu

Graf jest opcjonalny. Profil `demo` wyłącza połączenie z Neo4j. Po [przygotowaniu PostgreSQL](START.md) użyj oddzielnej bazy grafowej przeznaczonej na testy. Do tej próby wystarczy konto z prawem odczytu i zapisu danych grafu. Integrację sprawdzono na Neo4j 5.26 i sterowniku .NET 5.28.

Poniższy przykład zakłada zapisane połączenie PostgreSQL w [magazynie deweloperskim .NET](CONFIGURATION.md). Uruchom go w nowej sesji PowerShell 7 z katalogu repozytorium. Adres Neo4j powinien zawierać schemat i adres serwera. Dane logowania wprowadź w dwóch następnych polach. [Opis schematów połączeń](https://neo4j.com/docs/dotnet-manual/current/connect-advanced/) wyjaśnia różnice między rodzinami `bolt` i `neo4j`.

```powershell
$panel = "src/RAGAdminPanel"
$env:DOTNET_ENVIRONMENT = "Development"
$env:RAG__EmbeddingProvider = "Local"
$env:RAG__RerankingProvider = "Semantic"
try {
    $env:RAG__GraphDatabase__ConnectionString = Read-Host "Adres Neo4j"
    $env:RAG__GraphDatabase__Username = Read-Host "Użytkownik Neo4j"
    $env:RAG__GraphDatabase__Password = Read-Host "Hasło" -MaskInput
    dotnet run --project $panel -c Release --no-build --no-launch-profile -- --urls http://localhost:51843
}
finally {
    Remove-Item Env:RAG__GraphDatabase__ConnectionString -ErrorAction SilentlyContinue
    Remove-Item Env:RAG__GraphDatabase__Username -ErrorAction SilentlyContinue
    Remove-Item Env:RAG__GraphDatabase__Password -ErrorAction SilentlyContinue
}
```

Otwórz [Graf wiedzy](http://localhost:51843/graph). Wybierz organizację i użyj **Importuj dokumenty i fragmenty**. Po ponownym imporcie tych samych identyfikatorów liczba węzłów powinna pozostać bez zmian. Wybierz pustą organizację i wróć do poprzedniej, żeby sprawdzić zakres widoku.

### Jak działa import

- [Odczyt PostgreSQL](../src/RAGAdminPanel/Services/VectorStoreService.cs) pobiera do 200 najnowszych dokumentów wybranej organizacji z ich tekstem, pozycjami i metadanymi. Wektory pozostają w PostgreSQL.
- [Importer](../src/RAGAdminPanel/Services/Neo4jGraphDatabaseService.cs) zapisuje każdy dokument z fragmentami w osobnej transakcji. Części przechodzą partiami po 128. Przerwanie importu nie wycofuje ukończonych dokumentów. Możesz powtórzyć operację.
- Import używa identyfikatorów z bazy i tworzy powiązania dokumentów z fragmentami. Po ponownym podziale wycofuje poprzednie powiązania utworzone przez ten importer. Zachowuje ręczne dopiski i węzły z innymi połączeniami. Osobna funkcja łączenia przez model może przekazać treść zewnętrznemu dostawcy i wiązać się z opłatą.
- [Wspólna pula połączeń](../src/RAGAdminPanel/Services/GraphConnection.cs) porządkuje równoczesne importy tego samego dokumentu w jednym procesie. Przy wielu instancjach zaplanuj w Neo4j unikatowość pary `tenantId` i `id` dla etykiet `Document` i `Chunk`. Przed zmianami schematu sprawdź stan istniejących danych.

## Zakres danych

Standardowy widok rozpoznaje organizację po `tenantId`. Starsze węzły bez tego oznaczenia pozostają w bazie. Sprawdź ich pochodzenie przed migracją. Ponowny import może utworzyć obok nich węzły przypisane do właściwej organizacji.

Konsola Cypher jest domyślnie wyłączona. Przełącznik `RAG__GraphDatabase__EnableAdminConsole` dotyczy całego serwera. Po włączeniu konsola może wykonywać polecenia w zakresie uprawnień konta Neo4j, również poza wybraną organizacją. Pozostaw ją wyłączoną w panelu współdzielonym. Widok służy do pracy lokalnej z zaufanymi operatorami.
