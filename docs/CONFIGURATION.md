# Konfiguracja panelu

[Pierwsze uruchomienie](START.md) · [Graf dokumentów](GRAPH.md) · [Jak wykonać testy](TESTS.md)

Najkrótsza droga do podziału tekstu prowadzi przez [Fragment Lab](../tools/FragmentLab). Sam panel wymaga PostgreSQL z pgvector. Do sprawdzenia zapisu notatki i wyszukiwania po tytułach wystarczy pusty magazyn testowy. Klucze dostawców czatu i połączenie z grafem są opcjonalne.

## Połączenie z PostgreSQL

[Instrukcja startowa](START.md) używa zmiennej `RAG__PostgreSQL__ConnectionString` w jednym terminalu. Jeśli często wracasz do tej samej bazy, możesz zamiast tego użyć [magazynu deweloperskiego .NET](https://learn.microsoft.com/aspnet/core/security/app-secrets?view=aspnetcore-11.0). Działa on w środowisku Development. Zapisuje dane poza Git w profilu systemowym i nie szyfruje zawartości.

Poniższy przykład dla PowerShell 7 ustawia jeden wpis. Uruchom go w głównym katalogu projektu. Wykonaj ten krok tylko wtedy, gdy chcesz zapisać albo zmienić lokalne połączenie.

```powershell
$panel = "src/RAGAdminPanel"
try {
    $db = Read-Host "Połączenie PostgreSQL" -MaskInput
    if ([string]::IsNullOrWhiteSpace($db)) { throw "Pusta wartość" }
    @{ "RAG:PostgreSQL:ConnectionString" = $db } |
        ConvertTo-Json -Compress |
        dotnet user-secrets set --project $panel
}
finally {
    Remove-Variable db -ErrorAction SilentlyContinue
}
```

Po [kompilacji](START.md) możesz wracać do panelu jednym poleceniem.

`dotnet run --project src/RAGAdminPanel -c Release --no-build --launch-profile demo`

Jeśli trafiasz do innej bazy, sprawdź, czy zmienna procesu nie przesłania zapisanego wpisu. W zmiennych środowiskowych stosuj podwójne podkreślenie między członami nazwy. W magazynie .NET stosuj dwukropek. W środowisku serwerowym przekaż ustawienia z własnego magazynu sekretów. Pliki konfiguracyjne w repozytorium pozostaw bez haseł i kluczy.

### Co sprawdza serwer

1. [Walidacja](../src/RAGAdminPanel/Configuration/RAGConfiguration.cs) wymaga ustawienia bazy i sprawdza składnię. Brak połączenia lub niepełne ustawienia aktywnego grafu kończą start kodem 2.
2. [Przygotowanie bazy](../src/RAGAdminPanel/Data/PanelDatabase.cs) sprawdza dostęp do wskazanej bazy, stosuje migracje i weryfikuje rozszerzenie `vector`. Przy pierwszym starcie przygotuj też `uuid-ossp`. Użytkownik bazy musi mieć prawa do utworzenia i aktualizacji tabel.
3. Na pustej liście organizacji powstaje jeden wpis początkowy. Ponowne uruchomienie korzysta z istniejących danych.
4. Brak opcjonalnego indeksu HNSW może wydłużyć wyszukiwanie. Po uruchomieniu sprawdź stan w widoku **Diagnostyka**.

## Ustawienia organizacji

[Ustawienia](http://localhost:51843/settings?sekcja=wektory) działają dla organizacji wskazanej w nagłówku. Sekcje **Wektory**, **Czat**, **Ranking** i **Baza danych** mają własne adresy. W ramach otwartego formularza możesz wrócić do poprzedniej sekcji klawiszem Wstecz.

Przy zapisie panel [porównuje wersje profilu](../src/RAGAdminPanel/Services/SettingsService.cs). Jeśli ktoś zapisał nowszą wersję, zobaczysz komunikat, a Twoje pola pozostaną w formularzu. Zanim wybierzesz **Wczytaj nowszą wersję**, zanotuj zmiany, które chcesz ponownie zastosować. [Scalanie profilu](../src/RAGAdminPanel/Services/SettingsProfileJson.cs) zachowuje dodatkowe sekcje dokumentu JSON. Przywrócenie ustawień początkowych dotyczy pól obsługiwanych przez formularz.

Pola konfiguracji modeli mogą trafić do bazy organizacji. Do lokalnej próby zostaw pola kluczy puste. Przy pracy z właściwymi dokumentami ustal zasady dostępu do bazy, logów i kopii. Test połączeń, generowanie wektorów w usłudze zewnętrznej i wywołania modeli mogą naliczać opłaty. Profil demonstracyjny nie jest blokadą ruchu sieciowego.

## Indeks HNSW

[Edytor](../src/RAGAdminPanel/Components/HnswEditor.razor) pokazuje wartości początkowe z konfiguracji serwera. Przebudowa zmienia fizyczny indeks wspólny dla wszystkich organizacji tej bazy. Użyj okna serwisowego i sprawdź dostępne miejsce na indeks zastępczy.

- `RAG__PostgreSQL__HnswM` ustala parametr `m`. Zakres edytora to 2–100.
- `RAG__PostgreSQL__HnswEfConstruction` ustala rozmiar listy kandydatów przy budowie. Dla pgvector 0.8.2 wybierz wartość od dwukrotności `m` do 1000. Dla `m = 16` możesz użyć 64.
- `RAG__PostgreSQL__HnswEfSearch` steruje domyślną wartością na czas wyszukiwania. Nie wymaga przebudowy indeksu.

[Przebudowa](../src/RAGAdminPanel/Data/HnswIndex.cs) wymaga wyłącznego dostępu do tabeli wektorów. Zajęta tabela powoduje odmowę przed rozpoczęciem budowy. Udana operacja tworzy nowy indeks i zamienia go ze starym w jednej transakcji. Po utracie połączenia najpierw sprawdź aktualny stan w diagnostyce. Więcej szczegółów podają [opis HNSW w pgvector](https://github.com/pgvector/pgvector#hnsw) i [reguły tworzenia indeksów PostgreSQL](https://www.postgresql.org/docs/17/sql-createindex.html).
