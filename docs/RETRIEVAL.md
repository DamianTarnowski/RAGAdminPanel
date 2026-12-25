# Jak zweryfikować trafienia

[Start](START.md) · [Algorytmy](SOURCE_RANGES.md) · [Testy](TESTS.md)

**Ocena wyszukiwania** sprawdza, czy na liście wyników pojawiły się oczekiwane dokumenty. Nie generuje odpowiedzi i nie ocenia ich zgodności z faktami.

![Panel po wyszukaniu czterech pytań. Trzy mają właściwy dokument na pierwszym miejscu.](images/pomiar.png)

## Co oznacza wynik na ilustracji

Próba pochodzi z [testu panelu](../tests/browser/panel.cjs). Test tworzy trzy dokumenty w pustej organizacji. Wyszukuje słowa `barometr`, `zimorodek`, `zatoka` i ponownie `zimorodek`. Do ostatniego pytania celowo przypisuje dokument o ciśnieniu atmosferycznym. Pierwsze trzy trafienia są na pozycji 1, czwarte pytanie nie ma trafienia.

- **Hit@5** to udział pytań z przynajmniej jednym oczekiwanym dokumentem w pierwszej piątce.
- **MRR@10** to średnia odwrotność pozycji pierwszego prawidłowego wyniku w pierwszej dziesiątce. Trafienie na pozycji 2 wnosi 0,5. Brak trafienia wnosi 0.
- **Recall@10** to średnia część oczekiwanych dokumentów zwróconych w pierwszej dziesiątce. Każde pytanie ma tę samą wagę.

Powtórzone identyfikatory liczą się raz. Gdy oczekiwany jest jeden dokument i każde trafienie zajmuje pierwsze miejsce, wszystkie trzy miary mają tę samą wartość. Tutaj to 3/4. Zestaw służy wyłącznie do sprawdzenia obliczeń.

## Powtórzenie bez panelu i bazy

W katalogu głównym projektu uruchom Python 3.

`python eval/run_ragas.py --dataset eval/examples/retrieval.json --out scores.json`

[Zapis wejściowy](../eval/examples/retrieval.json) pochodzi z rzeczywistego eksportu z panelu. Zawiera wyłącznie identyfikatory tymczasowych dokumentów testowych i liczby. Skrypt ignoruje zapisane wartości miar i oblicza je z list dokumentów. Historyczna nazwa `run_ragas.py` pozostała dla zgodności z dotychczasową ścieżką. Polecenie nie uruchamia usługi RAGAS ani modelu językowego.

## Pomiar na własnych danych

Najprostsza próba korzysta z tytułów w bieżącej organizacji i opcjonalnie ze zbioru konkretnego asystenta. Ten sam tytuł po usunięciu skrajnych spacji i zamianie na małe litery daje jedno pytanie z wieloma dopuszczalnymi dokumentami. Ten tryb sprawdza działanie indeksu. Do oceny pytań użytkowników potrzebne są niezależne przykłady.

Przygotuj plik JSONL zakodowany w UTF-8. W każdym wierszu umieść jedno pytanie i listę oczekiwanych identyfikatorów. Poniższy identyfikator zastąp rzeczywistym ID z własnej biblioteki.

`{"query":"Jaki był opad?","expected_document_ids":["fb97534e-63e6-41f0-81d0-41fb8a4c8771"]}`

Możesz też przygotować początkową listę pytań z eksportu dokumentów zawierającego pola `id` i `title`.

`python eval/generate_dataset.py --corpus corpus.jsonl --out questions.jsonl --size 20`

Zmień tytuły na rzeczywiste pytania i sprawdź oczekiwane źródła. W panelu wybierz **Pytania z pliku JSONL**. Limit wynosi 2 MiB i 2000 pytań. Zapisany raport zawiera zwrócone oraz oczekiwane identyfikatory. Zachowaj oryginalną listę pytań osobno, w tej samej kolejności.

## Co porównywać

Uruchom wyszukiwanie tekstowe oraz warianty hybrydowe na tych samych dokumentach i pytaniach. Warianty hybrydowe korzystają z rzeczywistych wektorów lokalnego modelu BGE Micro v2 i pokazują, dla ilu pytań wystąpiły trafienia wektorowe. Dokumenty z innymi modelami mogą nadal trafić na listę dzięki dopasowaniu tekstu.

Anulowana próba, niedostępny zbiór lub błąd nie dostają wyniku. Dla starszych wpisów bez list identyfikatorów panel nie wyświetla niezweryfikowanych ocen. W historii rozpoznaje raporty `retrieval-v1` i [ponownie przelicza miary](../src/RAGAdminPanel/Services/RetrievalReport.cs) z zapisanych pozycji.
