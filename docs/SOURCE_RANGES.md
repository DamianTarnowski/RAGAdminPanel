# Od tekstu do cytatu

[Start](START.md) · [Ocena wyszukiwania](RETRIEVAL.md) · [Testy](TESTS.md)

## Jednostki i pozycje

W [bibliotece fragmentów](../src/RAGAdminPanel.Fragments/PassageSplitter.cs) pozycja początkowa należy do zakresu, a końcowa wskazuje pierwszą jednostkę po nim. Jednostką jest UTF-16. Dzięki temu `source[start..end]` w C# i `source.slice(start, end)` w JavaScripcie wskazują ten sam tekst.

Przykład z polskiej wersji narzędzia ma zakres 129–334. Jego długość to 205 jednostek. Pierwsze 36 pochodzi z poprzedniego fragmentu, więc ten zakres wnosi 169 nowych jednostek. Wspólna część może być krótsza od zadanej, jeżeli przesunięcie przecięłoby znak złożony.

## Gdzie powstaje tekst źródłowy

[Procesor dokumentów](../src/RAGAdminPanel/Services/DocumentProcessorService.cs) zachowuje białe znaki w treści TXT i Markdown. Przy PDF, DOCX i HTML pozycje odnoszą się do tekstu uzyskanego po odczytaniu formatu, a nie do bajtów pliku, współrzędnych na stronie ani znaczników HTML. W tabelach dokumentów Word kolejność wierszy i akapitów odpowiada ich kolejności w dokumencie.

Tryb stałej długości zatrzymuje się na ostatniej pełnej granicy znaku. Drugi tryb szuka granic sekcji, akapitów, zdań i słów, w tej kolejności. Minimalna długość jest preferencją dla **nowego** tekstu. Krótkie zakończenie pozostaje w indeksie. Gdy pojedynczy znak złożony nie mieści się nawet po usunięciu części wspólnej, klient otrzymuje odmowę z wyjaśnieniem.

## Zapis i aktualizacja

[Serwis indeksu](../src/RAGAdminPanel/Services/VectorStoreService.cs) zapisuje nowe dokumenty z fragmentami w jednej transakcji. Pozycje są zapisywane, jeśli zawartość rzeczywiście odpowiada wycinkowi dokumentu. Wcześniejsze rekordy bez potwierdzonych pozycji mają puste wartości. Automatyczne dopasowanie pierwszego wystąpienia byłoby mylące przy powtórzonym zdaniu.

Przy ponownym indeksowaniu obliczenia wykonuje się przed zmianą istniejącego indeksu. Zapis porównuje wersję dokumentu z odczytaną na początku. Konflikt wersji lub nieudane wstawienie nie powinny usuwać poprzednich fragmentów. [Testy na PostgreSQL](../tests/RAGAdminPanel.Tests/PostgresIndexTests.cs) obejmują równoległą zmianę wersji, wycofanie zapisu i ponowny odczyt metadanych.

Baza przechowuje wektory w kolumnie `vector(1536)`. Krótsze wektory uzupełniamy zerami i pamiętamy użyty wymiar. Dla dłuższego wektora zachowujemy pierwsze 1536 współrzędnych. Nie da się odtworzyć odciętej końcówki. Zgodna długość nie gwarantuje porównywalności modeli. Przy imporcie i wyszukiwaniu dobieraj ten sam model.

## Dwie listy, jeden wynik dokumentu

[Filtry dokumentów](../src/RAGAdminPanel/Data/DocumentScope.cs) są częścią zapytań tekstowych i wektorowych. Wyszukiwanie hybrydowe bierze pod uwagę najlepszy fragment dokumentu. Jeśli wiele najbliższych fragmentów pochodzi z jednego źródła i wypełnia okno kandydatów, zapytanie uzupełniające szuka różnych dokumentów.

[Łączenie wyników](../src/RAGAdminPanel/Services/HybridRanking.cs) obsługuje dwa sposoby.

- **RRF** dodaje po jednym składniku `1 / (K + pozycja)` z każdej listy, na której dokument wystąpił. Pozycje zaczynają się od 1. Brak na liście wnosi 0. Dla K równego 7 oraz pozycji 1 i 2 wynik to `1/8 + 1/9`.
- **Wagi** łączą sygnał semantyczny z dopasowaniem tekstowym podzielonym przez najlepszy dodatni wynik tekstowy. Uwzględniają również malejącą premię za świeżość. Wynik rankingu nie jest prawdopodobieństwem poprawnej odpowiedzi.

Kontekst dobierany jest dla konkretnego trafienia oraz jego modelu. [Łączenie sąsiadów](../src/RAGAdminPanel.Fragments/PassageContext.cs) usuwa powtórzenie tylko przy zgodności pozycji i treści. Brakujące odcinki są oddzielone wielokropkiem.

## Jak odtworzyć treść z eksportu

Plik `passages.json` z przeglądarki zawiera oryginał. Otwórz go w bezpiecznym dla tego dokumentu środowisku. Przykład w JavaScripcie przyjmuje obiekt po odczytaniu JSON.

```js
function verify(report) {
  let text = ""
  for (const p of report.passages) {
    const source = report.source.slice(p.start, p.end)
    if (source !== p.text) return false
    if (p.start + p.overlap !== text.length) return false
    text += p.text.slice(p.overlap)
  }
  return text === report.source
}
```
