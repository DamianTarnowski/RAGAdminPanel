# RAG Admin Panel

[English](README.md) · **Polski** · [Start lokalny](docs/START.md) · [Testy](docs/TESTS.md)

Znajdź w dokumencie dokładne miejsce, z którego pochodzi wynik wyszukiwania. Panel przechowuje zakresy tekstu razem z wektorami, łączy wyniki wyszukiwania tekstowego i wektorowego oraz porównuje je z oczekiwanymi dokumentami.

## Wypróbuj podział tekstu bez konta

**[Porównaj fragmenty notatek znad rzeki](https://app.aidamian.uk/portfolio/#pl/passages)**. Zmień limit części wspólnej i odczytaj zakres drugiego fragmentu. Pokaz korzysta z dziesięciu zapisanych podziałów w każdym języku.

Żeby podzielić własny tekst, uruchom lokalne narzędzie z tym samym kodem C# co importer. Zainstaluj SDK .NET 11 i w katalogu głównym projektu wykonaj polecenie.

`dotnet run --project tools/FragmentLab --launch-profile demo`

[Otwórz polską wersję na localhost:51842](http://localhost:51842/?lang=pl) · [Jak pobrać kod](docs/START.md#tylko-przeglądarka)

Do tej próby nie potrzebujesz bazy, modelu, klucza ani konta w chmurze. Po załadowaniu aplikacji tekst pozostaje w karcie przeglądarki. Użyj wbudowanych notatek terenowych albo otwórz plik TXT lub Markdown w kodowaniu UTF-8.

![Zaznaczony fragment notatki o zimorodku. Kolor pomarańczowy wskazuje część wspólną, a zielony nowy tekst.](docs/images/fragmenty.png)

1. Wybierz **Fragment 2**. Na przykładzie zakres zaczyna się na pozycji 129 i kończy tuż przed 334. Z 205 jednostek UTF-16 powtarza się 36, a 169 to nowy tekst.
2. Przełączaj **Zdania i akapity** oraz **Stałą długość**. Zmień limit lub część wspólną i sprawdź zaznaczenie w źródle.
3. Wybierz **Pobierz JSON**. Każdy fragment ma treść, pozycje, faktyczną długość części wspólnej i przyczynę podziału.

Aby odtworzyć dokument, z każdego kolejnego fragmentu usuń początkową część wspólną i połącz pozostały tekst. [Test przeglądarkowy](tests/browser/passages.cjs) robi to dla obu języków, końców linii CRLF i złożonych znaków Unicode. Zajrzyj do [algorytmu](src/RAGAdminPanel.Fragments/PassageSplitter.cs) i [testów granic](tests/RAGAdminPanel.Tests/PassageBoundaryTests.cs).

## Przelicz wynik wyszukiwania

[Zapis pomiaru](eval/examples/retrieval.json) zawiera identyfikatory źródeł dla czterech pytań z testowego zbioru. Treść pytań pozostaje poza raportem. Trzy razy oczekiwany dokument był na pierwszym miejscu. Do czwartego pytania celowo przypisano inny dokument. Do ponownego przeliczenia wystarczą Python 3 i biblioteka standardowa.

`python eval/run_ragas.py --dataset eval/examples/retrieval.json --out scores.json`

W tym przykładzie Hit@5, MRR@10 i Recall@10 wynoszą po **0,75**. To próba poprawności obliczeń. Nie pozwala ocenić jakości wygenerowanych odpowiedzi ani przewidzieć trafności dla innych dokumentów. Skrypt zachował historyczną nazwę i liczy wyłącznie wskaźniki wyszukiwania.

[Sprawdź, co mierzy raport](docs/RETRIEVAL.md)

## Prześledź drogę od dokumentu do wyniku

| Etap | Kod |
| --- | --- |
| Odczyt TXT, Markdown, HTML, DOCX i PDF | [Przetwarzanie dokumentu](src/RAGAdminPanel/Services/DocumentProcessorService.cs) |
| Porównanie podziału bez zapisu | [Obliczenia w pamięci](src/RAGAdminPanel/Services/DocumentComparison.cs) |
| Wspólny zapis dokumentu i fragmentów | [Magazyn PostgreSQL](src/RAGAdminPanel/Services/VectorStoreService.cs) |
| Wybór organizacji, asystenta, typu dokumentu, dat i tytułu | [Wspólne filtry](src/RAGAdminPanel/Data/DocumentScope.cs) |
| Łączenie wyników obu metod | [Wagi i RRF](src/RAGAdminPanel/Services/HybridRanking.cs) |
| Sprawdzenie wyniku | [Testy bazy](tests/RAGAdminPanel.Tests/PostgresIndexTests.cs) i [scenariusz w panelu](tests/browser/panel.cjs) |

Panel administracyjny działa w trybie Blazor Interactive Server z MudBlazor, EF Core i PostgreSQL z pgvector. Lokalny model ONNX pozwala obliczyć wektory bez dostawcy czatu. Panel zapisuje dokumenty na serwerze. Jeśli tekst ma pozostać w przeglądarce, skorzystaj z narzędzia opisanego na początku.

## Zobacz, co trafiło do grafu

[Profil lokalny](docs/CONFIGURATION.md) wymaga podania połączenia z PostgreSQL. Do pracy z lokalnymi wektorami wybierz `demo`. [Opcjonalny graf Neo4j](docs/GRAPH.md) korzysta z zapisanych identyfikatorów fragmentów. W dzienniku znad rzeki oba fragmenty obejmują wspólne 200 jednostek tekstu.

[![Trzy dokumenty, cztery fragmenty i cztery relacje. Zielone paski pokazują część wspólną fragmentów dziennika.](docs/images/graph.png)](docs/GRAPH.md)

[Uruchom panel](docs/START.md) · [Zobacz architekturę](docs/SOURCE_RANGES.md) · [Powtórz testy](docs/TESTS.md) · [Współpraca (EN)](CONTRIBUTING.md)
