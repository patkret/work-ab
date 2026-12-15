# REZ-101: wspólna mapa wpływu (analiza równoległa)

Data: 2026-12-15. Podstawa: `.plans/REZ-101-with-lsp.md`.
Metoda: trzech niezależnych podagentów (tylko odczyt), po jednym na `rezerwo-app`, `../rezerwo-e2e` i `../rezerwo-reports`. Wyniki scaliła sesja główna. Najważniejsze ustalenia potwierdziłam ponownie w kodzie (kolumna „Weryf.”). Agenci nie czytali poprzedniej analizy wpływu. Kod nie był zmieniany, testy i buildy nie były uruchamiane.

Oznaczenia:
- **F** (fakt): wynika wprost z kodu (plik:linia) albo z obliczeń na datach.
- **P** (przypuszczenie): wiedza o bibliotece, intencja autora albo decyzja, która jeszcze nie zapadła.
- **Weryf. ✔**: potwierdzone ponownie przez sesję główną po raporcie agenta.

## Najważniejsze ustalenia

| # | Ustalenie | Repo | Typ | Weryf. |
|---|---|---|---|---|
| 1 | **Krok 2 planu da błąd SQL.** Po `JOIN offices` kolumny `id` i `name` bez prefiksu są niejednoznaczne, bo tabela `offices` też je ma. Skutek: `GET /rooms` zwróci 500. Trzeba dodać prefiks `r.` do wszystkich kolumn i warunków. | app | F (`RoomsController.cs:21-22`, `001_init.up.sql:1,4`) | ✔ |
| 2 | **Rozbieżność z raportem jest głównie w chwili zapytania, nie w danych.** W poniedziałek 00:00–05:59 czasu lokalnego raport pokazuje już nowy tydzień, a API jeszcze poprzedni. Dotyczy wszystkich sal, także rezerwacji zgodnych ze złotą regułą 3. Rezerwacje z poniedziałku 00:00–05:59 łamią regułę 3 (08:00–20:00), więc w praktyce zdarzają się rzadko. | reports | F (obliczenia) | – |
| 3 | `rezerwo-e2e/tests/api-rooms.spec.ts` nie przejdzie bez dodania klucza. Uruchamia się jednak **tylko** z `REZERWO_API_URL`: bez tej zmiennej projekt `api` w ogóle nie istnieje. | e2e | F (`playwright.config.ts:6,23-25`) | – |
| 4 | Reguła 9 (dostęp do liczników) nie jest wdrożona. `GET /rooms` nie ma `[Authorize]`, a testy smoke i e2e wołają go jako pracownik (`X-User-Id: 1`). Rozstrzygnięcie zmieni kontrakt dla tych testów. | app, e2e | F | – |
| 5 | Plan nie testuje formatu `starts_at_utc` (TEXT, porównanie leksykalne). Wiersz zapisany jako `…T…Z` i parametr w formacie ze spacją porównają się błędnie (`'T' > ' '`). | app, reports | F (TEXT) / P (format Microsoft.Data.Sqlite) | – |
| 6 | Błędy sprzed REZ-101, wykryte przy okazji: (a) `api-client/index.test.ts` oczekuje `office: "Warszawa"`, a `mapRoom` czyta `raw.officeId`, więc z `office_id` da `"1"`, czyli test najpewniej już teraz nie przechodzi. (b) `BookingService` przy sprawdzaniu `minimum_notice` przelicza start w strefie Warszawy, a „teraz” w strefie biura. | app | F (kod) / P (wynik testu nieuruchomiony) | ✔ |

## Graf zależności

```
OpenWiki finance-week (pon 06:00 lokalnie)
   │
   ▼
FinanceWeek.Bounds (DLL, czas lokalny) ──► FinanceWeekWindow.ForOffice (nowy: → UTC, pon <06:00 → dzień wcześniej)
                                                   │
TimeProvider (Program.cs:10 / ApiFactory.Clock) ───┤
offices.time_zone ── JOIN (prefiksy!) ── RoomRow ──┤
bookings.starts_at_utc (TEXT, leksykalnie) ────────┤
                                                   ▼
                          RoomsController.List ─► Room.weekly_booking_count ─► GET /rooms
                                                                                  │
          ┌───────────────────────────────────────────────┬───────────────────────┼─────────────────────────┐
          ▼                                               ▼                       ▼                         ▼
 api-client mapRoom (pole odrzucane)        HttpSmokeTests (tylko 200)   e2e api-rooms.spec.ts      REZ-100 Story 1:
 → UI bez zmian                                                          (dokładne klucze,          „ta sama liczba
                                                                          tylko z REZERWO_API_URL)   co raport”
                                                                                                         │
                                                                                                         ▼
                                                                           raport_tygodniowy._week_bounds (pon 00:00)
                                                                           definicje.md (00:00, bookings_in_week)
```

Kod z regułą tygodnia, który dziś nie ma wywołań: `OccupancyWindow`, `OccupancyCacheKey`, `BookingExportKey` i `occupancy-caption.ts` w app, wszystkie fixture'y i `support/` w e2e, a w reports `rolling_activity.py` i `sql/*.sql` (oparte na tabelach spoza schematu).

## 1. `rezerwo-app`

### Zależności

| Plik | Symbol | Ustalenie | Typ |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `Room` | Rekord pozycyjny tworzony tylko w `RoomsController.List` (`:35`). Inne trasy go nie zwracają. | F |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:78-86` | `RoomRow` | Rekord `file`, używany tylko w `List`. | F |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:6,61-62` | `FinanceWeek.*` | `using` już jest. `Availability` używa `LocalDay` i `FollowingMidnightUtc`, a `Bounds` nie ma wywołań. | F |
| `api/src/Rezerwo.Api/Rezerwo.Api.csproj:8-10` | referencja DLL | Już istnieje. | F |
| `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek.Bounds` | Nazwa potwierdzona przez `strings`. Ciało znane tylko z dekompilacji LSP opisanej w planie. | F (nazwa) / P (ciało) |
| `api/src/Rezerwo.Api/Program.cs:10,30-35` | `TimeProvider`, seed | `TimeProvider` jest zarejestrowany. Seed czyta czas raz, przy budowie hosta. | F |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-28` | `Clock` | `FakeTimeProvider` startuje 2026-12-01T09:00Z (wtorek) i nie ma parametru czasu startowego. | F |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:41-148` | `SeedAsync` | Sale aktywne: 1–5 i 7–9, sala 6 nieaktywna. Nadchodzące rezerwacje zaczynają się od `now.Date+1` o 09/11/13/15 UTC. | F |
| `api/src/Rezerwo.Api/Infrastructure/Db.cs:110-129` | `SqliteDateTimeOffsetHandler` | Zapisuje `DateTimeOffset` jako `UtcDateTime`. Seed i `BookingService` przekazują `DateTime` UTC, więc format jest spójny. | F |
| `api/db/migrations/001_init.up.sql:5-6` | `starts_at_utc TEXT`, `ix_bookings_room_time` | Porównania są leksykalne, a indeks wspiera zliczanie. | F |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:16,36` | `/rooms` | Czyta odpowiedź jako `JsonElement[]` i sprawdza tylko kod 200. Wywołuje jako employee. | F |
| `web/packages/api-client/src/index.ts:48,51-53,76` | `ApiRoom`, `mapRoom` | Pola są przepisywane jawnie, więc nowe pole zostanie odrzucone. UI się nie zmieni. | F |
| `OccupancyWindow.cs`, `OccupancyCacheKey.cs`, `BookingExportKey.cs`, `web/apps/admin/components/occupancy-caption.ts` | – | Liczą tydzień od 00:00 albo po dacie. Brak wywołań produkcyjnych. | F |

### Miejsca wymagające zmian

| Plik | Symbol | Co i dlaczego | W planie? | Typ |
|---|---|---|---|---|
| `RoomsController.cs:21-22` | SQL `List` | `JOIN offices` z prefiksami `r.` (i aliasem `o.time_zone AS time_zone`), inaczej `ambiguous column name`. | **nie** | F |
| `RoomsController.cs:21-22` | `ORDER BY` | Brak sortowania. Po JOIN kolejność może się zmienić. Dodać `ORDER BY r.id` albo w testach porównywać zbiory. | **nie** | F / P (zmiana kolejności) |
| `RoomsController.cs:78-86` | `RoomRow` | Dodać `string time_zone`. Kolumny muszą odpowiadać parametrom konstruktora. | tak | F |
| `RoomsController.cs:11` | konstruktor | `(Db db, TimeProvider time)`. DI jest gotowe, nikt nie tworzy kontrolera ręcznie. | tak | F |
| `RoomModels.cs:3-11` | `Room` | `int weekly_booking_count` na końcu rekordu. Jedyne miejsce tworzenia: `RoomsController.cs:35`. | tak | F |
| `Rooms/FinanceWeekWindow.cs` (nowy) | `ForOffice` | Przeliczenie na UTC i korekta dla poniedziałku przed 06:00. Poniedziałek 06:00 nie trafia w przerwę zmiany czasu (zmiana jest w niedzielę). | tak | P (zależy od ciała `Bounds`) |
| zapytanie zliczające | `@start`, `@end`, `IN @ids` | Parametry jako `DateTime` UTC, jak w `RoomsController.cs:70-71`. | tak | F / P (rozwijanie `IN` przez Dappera) |
| `RoomsController.cs:10` | `[Authorize]` | Reguła 9 jest otwarta. Jeśli wejdzie do REZ-101, zmieni się kontrakt dla employee (smoke, e2e, `index.test.ts`). | otwarte | F |

### Luki w testach

| Obszar | Luka | Typ |
|---|---|---|
| format TEXT | Żaden test nie wstawia wiersza `…T…Z` na granicy tygodnia, więc błędne porównanie leksykalne przejdzie niezauważone. | F (TEXT) / P (format) |
| zmiana czasu | Brak tygodnia ze zmianą czasu (23–30.03: 167 h, 19–26.10: 169 h). Plan sprawdza tylko jedną chwilę latem. | F |
| „teraz” na granicy w HTTP | Poniedziałek 00:00–05:59 jest sprawdzany tylko w teście jednostkowym. W teście HTTP zegar to niedziela 12:00. | F |
| dwa biura naraz | Brak zegara ustawionego między 05:00Z a 06:00Z w poniedziałek, gdy Warszawa jest już w nowym tygodniu, a Lizbona jeszcze w starym. | F |
| autoryzacja | Brak testu, kto widzi licznik. | F |
| kolejność | Oczekiwanie „sale 1,2,3,4,5,7,8,9” jest kruche bez `ORDER BY`. | P |
| dane testowe | Rezerwacje Wisły od 04:59Z i od 05:00Z mogą łamać złotą regułę 1 (nakładanie). Liczeniu to nie szkodzi. | P |
| `AdjustTime` | Dostępność `AdjustTime` w `Microsoft.Extensions.TimeProvider.Testing` 9.10.0 nie jest zweryfikowana. Musi być wywołane przed pierwszym `CreateClient()` lub `app.Services`. | P |

## 2. `../rezerwo-e2e`

### Zależności

| Plik | Symbol | Ustalenie | Typ |
|---|---|---|---|
| `playwright.config.ts:12-26` | `projects` | `booking` i `admin` są zawsze, a `api` tylko przy `REZERWO_API_URL`. Serwery Next.js startują także dla `--project api`. | F |
| `tests/api-rooms.spec.ts:3-24` | test kontraktu | Jedyny test zależny od kształtu `GET /rooms`: dokładna posortowana lista 7 kluczy, `X-User-Id: 1`. | F |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | UI | Działają w trybie mock (`sampleRooms`), nie korzystają z licznika ani z tygodnia. | F |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `bookings_in_week: 1` | Granica pon 00:00 i nazwa z raportu. Nieimportowany. | F |
| `tests/fixtures/admin-kpi.json:7` | `nextGroupAt` | `2027-01-04T00:00:00+01:00`, czyli pon 00:00. Nieimportowany. | F |
| `tests/support/booking-summary.ts` | `ledgerBucket` | Poniedziałek wyznaczany z daty, bez godziny. Nieimportowany. | F |
| `tests/fixtures/finance-csv.ts`, `dashboard-calendar.ts`, `recurring-booking.ts` | – | Granulacja dzienna, bez związku z godziną 06:00. Nieimportowane. | F |

### Miejsca wymagające zmian

| Plik | Symbol | Co i dlaczego | W planie? | Typ |
|---|---|---|---|---|
| `tests/api-rooms.spec.ts:14-22` | lista kluczy | Dodać `"weekly_booking_count"` na końcu, bo `w` > `o`. Opisać w PR jako zamierzoną zmianę kontraktu. | tak (krok 7) | F |
| `tests/api-rooms.spec.ts` | wartość pola | Dodać asercję, że wartość jest liczbą całkowitą `>= 0`. | nie | P (rekomendacja) |
| `tests/fixtures/occupancy-response.ts:5` | `bookings_in_week: 1` | Według reguły 06:00 wynik to **2**: `occupancyAt` = 12-13T23:00Z (pon 00:00 CET) należy do tygodnia [12-07T05:00Z, 12-14T05:00Z), w którym są obie rezerwacje (22:59:59Z i 23:00Z). Do tego pole ma inną nazwę. | nie | F (obliczenia) / P (czy aktualizować, czy usunąć) |
| `tests/fixtures/admin-kpi.json:7` | `nextGroupAt` | Według reguły 06:00: `2027-01-04T06:00:00+01:00`. Nie wiadomo, czy `P53` to tydzień ISO, czy okres finansowy. | nie | F / P |
| `README.md` | scenariusze | Brak wzmianki o nowym polu i komendy uruchomienia projektu `api`. | nie | P |

Uwaga: `rezerwo-e2e/AGENTS.md` zakazuje zmian domenowych w tym repozytorium. Zmiana asercji kontraktu jest zgodna z tą zasadą. Przeliczanie fixture'ów według reguły tygodnia jest na granicy (P).

### Luki w testach

| Luka | Typ |
|---|---|
| Bez `REZERWO_API_URL` zwykłe `npm test` nie sprawdza kontraktu. Plan nie podaje, jak potwierdzić krok 7 (np. `REZERWO_API_URL=http://localhost:5078 npm test -- --project api`; port wzięty z README i `api-client`). | F / P (port) |
| Test kontraktu sprawdza tylko nazwy kluczy, a nie typ ani wartość. | F |
| Brak e2e dla granic tygodnia, stref i zmiany czasu. Całe pokrycie pochodzi z testów .NET. | F |
| UI działa w trybie mock, a `mapRoom` odrzuca pole, więc projekty `booking` i `admin` niczego nie wykryją. | F |
| Brak asercji, że `availability` i trasy admin nie dostały nowego pola. | F |

## 3. `../rezerwo-reports`

### Zależności

| Plik | Symbol | Ustalenie | Typ |
|---|---|---|---|
| `raport_tygodniowy.py:20-25` | `_week_bounds` | Tydzień od poniedziałku `time.min` (00:00) w strefie biura, przeliczany na UTC. Zmiana czasu obsłużona poprawnie. | F |
| `raport_tygodniowy.py:59-63` | `rows_for_report` | Tydzień wyznaczany z **daty** lokalnej, a nie z chwili. Czyta tylko tabele ze schematu aplikacji. | F |
| `raport_tygodniowy.py:12-17` | `_utc` | Akceptuje `T` albo spację, z `Z` albo bez. Testy podają tylko `…T…Z`. | F |
| `raport_tygodniowy.py:72`, `definicje.md:3,5-11,23` | `bookings_in_week`, definicja „Week” | Pon 00:00 – koniec niedzieli. „Inne systemy powinny dawać te same wyniki” i używać nazwy `bookings_in_week`. Bezpośrednio sprzeczne z decyzją w planie. | F |
| `exports/finance_partition.py` | `partition_key` | Okresy 7-dniowe od 2025-01-06, liczone na dacie. Testowane w `test_export_contract.py`, niezależne od godziny. | F |
| `exports/rolling_activity.py`, `sql/data_freshness.sql` | okna kroczące | Nie zależą od początku tygodnia. Nieużywane. | F |
| `sql/manager_digest.sql`, `room_history.sql`, `office_utilization.sql` | – | Tydzień od północy po dniu (`%W` to nie ISO, `date_trunc` to PostgreSQL). Tabele `room_occupancy_day` i `booking_fact` nie istnieją w schemacie aplikacji. Nieużywane i nietestowane. | F |

### Rozbieżności z API po REZ-101 (raport bez zmian)

Granice tygodnia od 7.12.2026: Warszawa – raport [12-06T23:00Z, 12-13T23:00Z), API [12-07T05:00Z, 12-14T05:00Z). Lizbona – raport [12-07T00:00Z, 12-14T00:00Z), API [12-07T06:00Z, 12-14T06:00Z).

| Przypadek | Przykład | Typ |
|---|---|---|
| (a) rezerwacja w pon 00:00–05:59 lokalnie | `2026-12-14T03:00Z` (Warszawa 04:00). Raport przypisuje ją do tygodnia 14.12, API do tygodnia 7.12. Wymaga danych spoza złotej reguły 3. | F |
| (b) zapytanie w pon 00:00–05:59 lokalnie | `now=2026-12-14T02:00Z`: raport liczy nowy tydzień, API poprzedni, więc różnią się wszystkie sale. Okno rozbieżności to 6 h tygodniowo na biuro (Warszawa zimą 23:00Z–05:00Z, Lizbona zimą 00:00Z–06:00Z). Przy `05:30Z` API Warszawy jest już w nowym tygodniu, a API Lizbony jeszcze w starym. | F |
| zmiana czasu | Oba systemy liczą od godziny lokalnej, więc zmiana czasu nie jest osobnym źródłem różnic (oba tygodnie mają 167 h albo 169 h). | F |
| porównanie dat | Raport parsuje daty, API według planu porównuje tekst. Przy formatach mieszanych w bazie wyniki mogą się różnić nawet poza oknem 00–06. | F / P |
| zakres i klucz | API zwraca tylko bieżący tydzień, a raport ma też `--tydzien`. Raport identyfikuje sale nazwą, a nie `id`. | F |

### Miejsca wymagające zmian (Story 1, poza REZ-101)

| Plik | Symbol | Co | Typ |
|---|---|---|---|
| `raport_tygodniowy.py:22,24` | `_week_bounds` | `time.min` → `time(6, 0)`. | F |
| `raport_tygodniowy.py:63` | `rows_for_report` | Wyznaczać tydzień z chwili: w poniedziałek przed 06:00 użyć dnia poprzedniego. | F |
| `raport_tygodniowy.py:28-34`, `README.md` | `--tydzien` | Zdecydować, co oznacza data poniedziałku (proponowane: tydzień od 06:00 tego dnia). | P |
| `raport_tygodniowy.py:72`, `definicje.md` | pole i definicja | 06:00 i `weekly_booking_count` (ewentualnie alias). To zmiana kontraktu eksportu. | F |
| `sql/*.sql` | – | Nie dadzą się wyrazić z dokładnością do 06:00. Usunąć albo oznaczyć jako martwe. | P |

### Testy, które nie przejdą po przejściu raportu na 06:00 (`tests/test_raport.py`)

| Linia | Test | Obecnie → po zmianie | Typ |
|---|---|---|---|
| 54 | `test_report_shows_new_week_at_0030_on_monday_office_time` (2. asercja) | 2 → **1**: o 00:30 w poniedziałek trwa jeszcze tydzień od 7.12. | F |
| 70 | `test_boundary_and_dst_week_end_are_local_boundaries` (grudzień) | 1 → **2**: rezerwacje z niedzieli 23:59:59 i poniedziałku 00:00 należą do tego samego tygodnia. | F |
| 75 | ten sam test (marzec, zmiana czasu) | 1 → **2**. Wykonanie tu nie dojdzie, bo test przerwie się na linii 70. | F |
| 96 | `test_json_export_uses_bookings_in_week` | Nie przejdzie dopiero po zmianie nazwy pola. | F |
| 40, 53, 61-62, 83-88 | pozostałe | Przechodzą. | F |

### Luki w testach

| Luka | Typ |
|---|---|
| Testy obejmują tylko Warszawę. Brakuje Lizbony i dwóch biur z różnymi granicami. | F |
| `now` testowane tylko o 00:30. Brakuje 05:59/06:00 i `now` bez strefy. | F |
| Brak testu CLI i `--tydzien` (poniedziałek, niedziela, zły format). | F |
| `_utc` testowany tylko na `…T…Z`. Brakuje formatu ze spacją, bez `Z`, z 7 cyframi ułamka i z offsetem. | F |
| Brakuje jesiennej zmiany czasu. | F |
| Brak testu zgodności raport–API na tych samych danych, którego wymaga Story 1. | F |

## Uwagi do planu `REZ-101-with-lsp.md`

| Miejsce w planie | Uwaga | Typ |
|---|---|---|
| Krok 2 (JOIN) | Brakuje prefiksów kolumn. Bez nich zapytanie się nie wykona. | F ✔ |
| Krok 2 / test HTTP | Brakuje `ORDER BY`, a test oczekuje dokładnej listy sal. | F / P |
| Krok 7 (e2e) | Teza się zgadza. Brakuje informacji, że test uruchamia się tylko z `REZERWO_API_URL`, i komendy, którą go uruchomić. | F |
| Lista zmian w plikach | Pomija martwe fixture'y e2e z regułą 00:00 i `bookings_in_week`. | F |
| Otwarta kwestia 2 | Opisuje tylko rezerwacje z okna 00–06. Pomija rozbieżność w chwili zapytania (przypadek b), która jest częstsza. | F |
| Otwarta kwestia 3 (port wzoru do Pythona) | Ostrzeżenie jest trafne: w Pythonie `(0 - (dow + 6)) % 7` daje następny poniedziałek, a z `weekday()` myli się nawet w poniedziałek. Przenoszenie nie jest jednak potrzebne, bo `_week_bounds` już poprawnie wyznacza poniedziałek. Wystarczy `time(6, 0)` i korekta dla poniedziałku przed 06:00. | F |
| Ciało `Bounds` | Repozytorium potwierdza tylko nazwy metod. Wzór i czas lokalny pochodzą z dekompilacji LSP. | P |
| `AdjustTime` w 9.10.0 i kompilacja | Nadal niezweryfikowane. | P |
| Pozostałe tezy planu | `TimeProvider` jest zarejestrowany. `Room` występuje tylko w `GET /rooms`. Filtr `TABLICA` daje sale 1,2,3,8. Seed przy zegarze 29.11 nie trafia w tydzień 23–30.11. Daty 23.11 i 13.07.2026 to poniedziałki, a 29.11 to niedziela. | F |

## Sugerowane uzupełnienia planu

1. Dodać do kroku 2 prefiksy `r.` i `ORDER BY r.id`.
2. Dodać do testu HTTP przypadek z zegarem w poniedziałek między 05:00Z a 06:00Z: Warszawa jest już w nowym tygodniu, Lizbona jeszcze w starym.
3. Dodać do testów tydzień ze zmianą czasu i wiersz zapisany jako `…T…Z` na granicy (albo zapisać w planie, że format jest gwarantowany przez warstwę zapisu).
4. Dopisać w kroku 7 komendę uruchomienia projektu `api` w e2e i decyzję w sprawie martwych fixture'ów.
5. Do Story 1 przenieść rozbieżność (b) jako główne ryzyko zgodności z raportem.
6. Błędy sprzed REZ-101 (`mapRoom`/`index.test.ts`, strefa w `minimum_notice`) zgłosić osobno.
