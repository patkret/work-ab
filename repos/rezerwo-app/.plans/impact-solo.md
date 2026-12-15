# REZ-101: analiza wpływu (praca solo, jeden wątek)

Podstawa: `.plans/REZ-101-with-lsp.md`. Analizę zrobiłam w jednym wątku, bez podagentów, na podstawie lektury kodu w `rezerwo-app`, `../rezerwo-e2e` i `../rezerwo-reports` oraz workflow `../../.github/workflows/rooms-ci.yml`. Nie czytałam `.plans/REZ-101-impact.md` ani `.plans/impact-parallel.md`, żeby wynik dało się z nimi porównać.

Niczego nie kompilowałam ani nie uruchamiałam: lokalnie nie ma SDK .NET ani `web/node_modules`. Wnioski oznaczone „do potwierdzenia” wymagają uruchomienia.

## Podsumowanie

| Projekt | Wymagana zmiana w REZ-101 | Ryzyko |
|---|---|---|
| `rezerwo-app/api` | Tak: `Room`, `RoomsController`, nowy `FinanceWeekWindow`, dwa nowe pliki testów | Średnie: format `starts_at_utc`, zegar testowy, otwarta kwestia autoryzacji |
| `rezerwo-app/web` | Nie. `mapRoom` pomija nieznane pola | Niskie. Jest jeden wcześniejszy błąd mapowania (sekcja 2.3) |
| `rezerwo-e2e` | Tak: jeden klucz w `tests/api-rooms.spec.ts` | Wysokie: ten test nie uruchamia się w CI |
| `rezerwo-reports` | Nie w kodzie. Rozbieżność definicji trzeba udokumentować | Średnie: inna granica tygodnia i inna nazwa pola niż w `definicje.md` |

## 1. Mapa zależności

```
GET /rooms ── RoomsController.List ── RoomModels.Room (kontrakt JSON, snake_case)
   │              ├── rooms JOIN offices (time_zone)            [nowe]
   │              ├── TimeProvider (DI, Program.cs:10)          [nowe w tym kontrolerze]
   │              └── FinanceWeekWindow → FinanceWeek.Bounds    [nowe; api/lib/Rezerwo.Finance.Weeks.dll]
   │
   ├── konsumenci HTTP
   │    ├── web/packages/api-client getRooms → mapRoom (booking + admin)
   │    ├── api/tests HttpSmokeTests (/rooms, /rooms?officeId=2, X-User-Id: 1)
   │    └── rezerwo-e2e tests/api-rooms.spec.ts (dokładny zestaw kluczy, X-User-Id: 1)
   │
   └── ta sama metryka poza API (bez zależności w kodzie, tylko w definicji)
        ├── rezerwo-reports raport_tygodniowy.py (--json: bookings_in_week, tydzień od 00:00)
        └── rezerwo-reports definicje.md (wymaga tej samej liczby i nazwy pola w API)
```

`Room` jest używany tylko w `RoomsController.List`. `AdminRoomsController` zwraca `{ id }` albo `204`, więc zmiana rekordu go nie dotyczy. `OccupancyWindow` i `Maintenance/OccupancyCacheKey` liczą tydzień od północy i nie mają związku z nową ścieżką: plan słusznie ich nie zmienia.

## 2. rezerwo-app

### 2.1 API: miejsca zmian (potwierdzone w kodzie)

| Plik | Zmiana | Uwagi z weryfikacji |
|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `int weekly_booking_count` na końcu `Room` | Pozycyjny rekord: jedyne wywołanie konstruktora to `RoomsController.cs:35`. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | `RoomsController(Db db, TimeProvider time)` | `TimeProvider` jest singletonem (`Program.cs:10`), a `ApiFactory` podmienia go na `FakeTimeProvider`. |
| `RoomsController.cs:20-24` | `JOIN offices`, kolumna `o.time_zone` | Kolumny z `JOIN` trzeba kwalifikować aliasem (`r.id`, `r.office_id`, `r.name`), bo `offices` też ma `id` i `name`. Bez tego SQLite zgłosi `ambiguous column name`. Plan tego nie mówi wprost. |
| `RoomsController.cs:78-86` | `string time_zone` w `RoomRow` | Rekord jest `file`-scoped i mapowany pozycyjnie przez Dapper, więc kolejność kolumn w `SELECT` musi być zgodna z kolejnością parametrów. |
| `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` (nowy) | Opakowanie `FinanceWeek.Bounds` | Wzór z planu sprawdziłam ręcznie dla poniedziałku, wtorku i niedzieli: wynik jest poprawny. |

### 2.2 API: ryzyka, których plan nie zamyka

1. **Format `starts_at_utc` a porównanie leksykalne.** Kolumna jest typu `TEXT` (`001_init.up.sql:5`). Wszystkie zapisy w aplikacji (`BookingService.cs:73-74`, `:138-145`, seed `SqliteExtensions.cs:163-181`) przekazują `DateTime` (`.UtcDateTime`). Własny handler Dappera (`Db.cs:125-128`) też zamienia `DateTimeOffset` na `DateTime`. Microsoft.Data.Sqlite zapisuje `DateTime` w formacie ze spacją (`yyyy-MM-dd HH:mm:ss…`). *Do potwierdzenia uruchomieniem: format pochodzi ze znajomości biblioteki, nie z odczytu bazy.* Wniosek: parametry `@start` i `@end` muszą być typu `DateTime`, tak jak w planie. Test HTTP nie może wstawiać rezerwacji jako literałów `"2026-11-23T05:00:00Z"`, bo `'T' > ' '` i porównanie przesunie granice. Plan wymaga wstawiania przez Dapper z `DateTime`. Warto to opisać w komentarzu testu, bo `rezerwo-reports` i `rezerwo-e2e` używają formatu z `T`.
2. **Cofnięcie zegara w teście.** `ApiFactory.Clock` startuje od `2026-12-01T09:00Z` (`ApiFactory.cs:16-18`), a test potrzebuje `2026-11-29`. `FakeTimeProvider.SetUtcNow` nie pozwala cofać czasu, więc plan słusznie wskazuje `AdjustTime`. Dostępność tej metody w wersji `9.10.0` jest *do potwierdzenia*. Jeśli jej nie ma, można dodać do `ApiFactory` konstruktor z czasem startowym zamiast `AdjustTime`.
3. **Seed i bieżący tydzień.** Przy domyślnym zegarze `2026-12-01` seed tworzy 20 rezerwacji między 02.12 a 06.12 (`SqliteExtensions.cs:122-148`). Wpadają one w tydzień od 30.11 06:00, więc liczniki w `HttpSmokeTests` i w dev API nie będą zerami. Nie łamie to istniejących testów, bo nie sprawdzają wartości. Plan ustawia zegar na 29.11 i wtedy seed wypada poza tydzień 23–30.11. Sprawdziłam to: historia to październik 2026, nadchodzące rezerwacje zaczynają się 30.11 o 09:00Z, a granica dla Warszawy to 05:00Z.
4. **Pusta lista `@ids`.** Gdy filtr `equipment` odrzuci wszystkie sale biura, warto pominąć zapytanie zamiast polegać na tym, jak Dapper rozwija pustą listę w `IN`.
5. **Autoryzacja (otwarta kwestia 1).** To największy punkt sporny, z kilkoma zależnościami:
   - `GET /rooms` jest wywoływany jako pracownik (`X-User-Id: 1`) w `HttpSmokeTests.cs:16-19,31-36`, w `rezerwo-e2e/tests/api-rooms.spec.ts:4-6` i w `web/packages/api-client` (`index.ts:71`, domyślnie `"1"`). Dodanie `[Authorize(Roles=…)]` na całej trasie zepsuje aplikację pracownika i trzy testy.
   - Ukrywanie pola dla pracownika (reguła 9 epiku) powoduje, że zestaw kluczy zależy od roli. Test kontraktu e2e sprawdza jeden zestaw kluczy dla `X-User-Id: 1`, więc wymagałby wariantu dla managera (`7`/`8`) i admina (`9`).
   - Zakres „tylko biuro managera” wymaga claimu `office_id` (`DevAuthenticationHandler.cs:39`) i wzorca jak w `AdminRoomsController.AllowedOffice`.
   Decyzja nie należy do analizy wpływu. Każda opcja zmienia jednak listę testów do aktualizacji, więc decyzja powinna zapaść przed implementacją.
6. **Aktualność (wymaganie 4 epiku, maks. 1 minuta).** Licznik liczony przy każdym żądaniu spełnia to wymaganie. Nie należy używać istniejącego `OccupancyCacheKey`: liczy tydzień od północy, a pod względem cache'u jest to osobny temat.

### 2.3 Web: brak wymaganych zmian, ale są zależności

- `web/packages/api-client/src/index.ts:48-53`: `ApiRoom` i `mapRoom` przepisują tylko znane pola, więc nowe pole jest ignorowane. Test `index.test.ts:19-21` używa `toEqual` na wyniku `mapRoom`, więc nowe pole go nie zepsuje.
- Następne zadanie ze Story 1 (panel managera) będzie musiało dodać `weekly_booking_count` do `ApiRoom` i `Room` (camelCase w `Room`) oraz do `sampleRooms` (tryb `mock`, z którego korzystają testy e2e UI).
- `apps/admin/components/AdminPage.tsx:20` pobiera sale z domyślnym `X-User-Id: 1` (pracownik). Jeśli autoryzacja zostanie wprowadzona na poziomie pola, panel nie zobaczy licznika, dopóki nie będzie pracował jako manager.
- **Wcześniejsza niezgodność (spoza REZ-101):** `mapRoom` wyznacza biuro jako `officeNames[raw.officeId ?? 0]`, a API zwraca `office_id`. Dla `{ office_id: 1 }` wynik to `"1"`, nie `"Warszawa"`. Test `index.test.ts:19-21` oczekuje `"Warszawa"`, więc według lektury kodu powinien dziś nie przechodzić. *Do potwierdzenia:* nie uruchomiłam `vitest`, bo brak `node_modules`. Dotyczy to Story 1, bo filtr biura w `AdminPage.tsx:25` porównuje nazwy.

## 3. rezerwo-e2e

| Plik | Wpływ |
|---|---|
| `tests/api-rooms.spec.ts:14-22` | **Wymagana zmiana.** Dodać `"weekly_booking_count"` do posortowanej listy, między `"office_id"` i końcem listy: `…, "name", "office_id", "weekly_booking_count"`. |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | Bez zmian. Działają w trybie `mock` na `sampleRooms` i nie wywołują API. |
| `tests/fixtures/occupancy-response.ts` | Nieużywany (brak importów), ale opisuje tę samą metrykę jako `bookings_in_week` z granicą o północy (`2026-12-13T23:00:00Z`). Jest sprzeczny z decyzją REZ-101 i może wprowadzić w błąd przy Story 1. Proponuję oznaczyć go albo usunąć w osobnym zadaniu. |
| `tests/fixtures/admin-kpi.json`, `finance-csv.ts` | Nieużywane. Zakładają tydzień od poniedziałku 00:00 (`nextGroupAt …T00:00:00+01:00`). To ten sam rodzaj rozbieżności, poza zakresem REZ-101. |

### Luka: test kontraktu nie uruchamia się w CI

- `playwright.config.ts:23-25` dodaje projekt `api` tylko wtedy, gdy ustawiono `REZERWO_API_URL`.
- `../../.github/workflows/rooms-ci.yml` nie ustawia tej zmiennej i nie uruchamia API. Nie wywołuje też `dotnet test` ani `./check.sh api`, tylko `vitest` i e2e w trybie `mock`.
- Skutek: ani nowe testy C#, ani zmiana kontraktu w `api-rooms.spec.ts` nie zostaną sprawdzone w PR. Zielony CI nic nie mówi o REZ-101. Trzeba je uruchomić lokalnie albo w kontenerze `dotnet` i opisać wynik w PR.

## 4. rezerwo-reports

Kod raportu nie zależy od API: czyta SQLite bezpośrednio. Zmiana w REZ-101 go nie psuje. Wpływ dotyczy **definicji**:

| Aspekt | `definicje.md` / `raport_tygodniowy.py` | REZ-101 (OpenWiki) |
|---|---|---|
| Początek tygodnia | poniedziałek 00:00 lokalnie (`_week_bounds`, `time.min`) | poniedziałek 06:00 lokalnie |
| Nazwa pola | `bookings_in_week` (`definicje.md:23`, `--json`) | `weekly_booking_count` |
| Status, data startu, sale aktywne, 0 dla pustych | zgodne | zgodne |

Obserwacja ważna dla Story 1: reguła 3 (godziny 08:00–20:00) sprawia, że poprawna rezerwacja nie może zacząć się między poniedziałkiem 00:00 a 06:00. **Dla tego samego tygodnia liczby będą więc w praktyce równe.** Różnią się w dwóch przypadkach:
1. **W poniedziałek między 00:00 a 06:00 lokalnie** API pokazuje jeszcze poprzedni tydzień, a raport bez `--tydzien` już nowy. Przez sześć godzin te dwa źródła porównują różne tygodnie.
2. **Dane spoza reguły 3**, na przykład wstawione bezpośrednio do bazy, tak jak w testach granicznych REZ-101.

Inne definicje tygodnia w repozytorium, które trzeba objąć wyrównaniem w Story 1 (poza zakresem REZ-101):
- `sql/manager_digest.sql`: tydzień od poniedziałku 00:00, liczony przez `strftime('%w')`.
- `sql/room_history.sql`: `%Y-P%W`. Tydzień 00 obejmuje dni przed pierwszym poniedziałkiem roku, więc tydzień na przełomie roku dzieli się na dwa okresy.
- `sql/office_utilization.sql`: składnia PostgreSQL (`date_trunc`, `AT TIME ZONE`, `::date`), która nie zadziała na SQLite. Narusza też regułę repozytorium „only the SQLite schema”.
- `exports/finance_partition.py`: tygodnie od epoki `2025-01-06` (poniedziałek 00:00, bez strefy czasowej).
- Tabele `room_occupancy_day`, `booking_fact` i `room_source` nie istnieją w schemacie aplikacji (`001_init.up.sql`).

Rekomendacja w ramach REZ-101: nie zmieniać kodu `rezerwo-reports`. W opisie PR wskazać rozbieżność z `definicje.md` (granica i nazwa pola) i podlinkować źródło decyzji (OpenWiki `week-policy.md#finance-week`). Wyrównanie definicji należy do Story 1. Uwaga z planu o `%` w Pythonie przy przenoszeniu `Bounds` pozostaje aktualna. W Pythonie `weekday()` zaczyna się od poniedziałku (`0`), więc najprostszy odpowiednik to `day - timedelta(days=day.weekday())` z poprawką na 06:00, a nie przepisanie wzoru z C#.

## 5. Luki w testach

| # | Luka | Gdzie | Propozycja |
|---|---|---|---|
| 1 | Nowe testy C# i kontrakt e2e nie działają w CI | `rooms-ci.yml`, `playwright.config.ts` | Uruchomić `./check.sh api` i `REZERWO_API_URL=… npm test -- --project api` lokalnie lub w kontenerze. Rozszerzenie CI to osobne zadanie. |
| 2 | Brak testu, że rezerwacja **anulowana** w oknie nie jest liczona | `WeeklyRoomCountTests` | Upewnić się, że dane testowe z `REZ-101-without-lsp.md` mają rezerwację `cancelled` wewnątrz tygodnia. Jeśli nie, dodać ją (reguła biznesowa ticketu). |
| 3 | Brak testu wpływu formatu zapisu (`T` a spacja) | `WeeklyRoomCountTests` | Komentarz i wstawianie wyłącznie przez `DateTime`. Opcjonalnie jedna rezerwacja utworzona przez `POST /bookings`, która sprawdza zgodność z rzeczywistą ścieżką zapisu. |
| 4 | Brak testu dla `GET /rooms` z filtrem, który odrzuca wszystkie sale biura (pusta lista `@ids`) | `WeeklyRoomCountTests` | Np. `equipment=projektor&officeId=…`, gdy biuro nie ma takiej sali. Oczekiwany wynik: `200` i `[]`. |
| 5 | Brak testu autoryzacji licznika | zależy od decyzji w otwartej kwestii 1 | Po decyzji dodać przypadki: pracownik, manager własnego i cudzego biura, admin. Zaktualizować `HttpSmokeTests` i `api-rooms.spec.ts`. |
| 6 | Brak testu, że `Availability` nie zmienia zachowania po wstrzyknięciu `TimeProvider` | `HttpSmokeTests` (istniejący) | Istniejące przypadki `Lisbon_room_availability_*` sprawdzają tylko status 200. Plan mówi, że trasa się nie zmienia, ale nie ma asercji na treść odpowiedzi. Wystarczy upewnić się, że w `Availability` nie ma zmian w diffie. |
| 7 | `FinanceWeekWindow` nie ma przypadku dla Lizbony w czasie letnim | `FinanceWeekWindowTests` | Plan ma lato tylko dla Warszawy. Dla Lizbony warto dodać przypadek, np. `2026-07-13T05:00:00Z` (06:00 WEST), żeby oba biura miały przypadek DST. |
| 8 | Test `api-client` prawdopodobnie już teraz nie przechodzi (`office_id` → `"1"`) | `web/packages/api-client/src/index.test.ts:19` | Do potwierdzenia przez `./setup.sh web && ./check.sh web`. Spoza REZ-101, ale ważne dla Story 1. |
| 9 | Nieużywane fixture'y e2e utrwalają definicję tygodnia od północy | `rezerwo-e2e/tests/fixtures/*` | Oznaczyć albo usunąć przy wyrównaniu definicji w Story 1. |

## 6. Kolejność prac (propozycja)

1. Rozstrzygnąć autoryzację (otwarta kwestia 1), bo od niej zależy lista testów do zmiany.
2. API: `FinanceWeekWindow` i `FinanceWeekWindowTests`, następnie `Room`, `RoomsController` i `WeeklyRoomCountTests`.
3. `./check.sh api` w kontenerze `dotnet`.
4. `rezerwo-e2e/tests/api-rooms.spec.ts`, uruchomione z `REZERWO_API_URL` wskazującym działające API.
5. PR: opis zmiany kontraktu, rozbieżności z `definicje.md`, informacja, że CI nie pokrywa API, oraz wyniki lokalnych uruchomień.
