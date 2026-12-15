# REZ-101: mapa wpływu zmiany początku tygodnia (00:00 → poniedziałek 06:00)

Data analizy: 2026-12-15. Źródło reguły: `.plans/REZ-101.md` (OpenWiki, `finance-week`).
Zakres: statyczny przegląd kodu w `rezerwo-app`, `../rezerwo-e2e`, `../rezerwo-reports`. Kod nie był zmieniany, testy nie były uruchamiane.

Oznaczenia:
- **U (ustalenie)** – wynika wprost z kodu: wywołania sprawdzone grepem, wynik testu przeliczony ręcznie z wartości w pliku.
- **P (przypuszczenie)** – zależy od przyszłej decyzji, nieznanego kodu (DLL) albo intencji autora fixture'a.

## Skrót

1. Reguła 06:00 jest dziś tylko w planie. Każde miejsce w kodzie, które liczy tydzień, liczy go od poniedziałku 00:00 (albo od daty poniedziałku, bez godziny).
2. Jedyny działający kod, który da różny wynik, to raport `../rezerwo-reports/raport_tygodniowy.py`. Rozbieżność z nowym licznikiem API jest szersza niż opisuje plan (patrz R1).
3. Gotowe helpery tygodniowe w API (`OccupancyWindow`, `BookingExportKey`, `OccupancyCacheKey`) nie mają wywołań produkcyjnych. Zmieniają wynik tylko wtedy, gdy ktoś użyje ich w REZ-101.
4. Fixture'y tygodniowe w `rezerwo-e2e` nie są importowane przez żaden test. Zmiana nie wpłynie na wynik `npm test`, ale fixture'y kodują regułę 00:00.
5. Niezależnie od reguły tygodnia, samo dodanie pola `weekly_booking_count` złamie test kontraktu `rezerwo-e2e/tests/api-rooms.spec.ts` (jeśli jest uruchamiany z `REZERWO_API_URL`).

## Graf zależności

```
OpenWiki finance-week (pon 06:00)
        │
        ▼
rezerwo-app  RoomsController.List  ──(nowe)── weekly_booking_count ──► GET /rooms
        │                                                          │
        │  nie używa (dziś):                                       ├─► rezerwo-e2e api-rooms.spec.ts (dokładny zestaw pól)
        │  OccupancyWindow.ForOffice (00:00) + OccupancyWindowTests├─► web api-client mapRoom (pole odrzucane)
        │  BookingExportKey.Build (ISO week)                       │
        │  OccupancyCacheKey.ForOffice (epoka pon)                 ▼
        │  FinanceWeek.* (DLL, tylko Availability)        REZ-100 Story 1: „ta sama liczba co raport”
        │                                                          │
        ▼                                                          ▼
dane: bookings.starts_at_utc, offices.time_zone ◄──── rezerwo-reports raport_tygodniowy._week_bounds (00:00)
                                                       + tests/test_raport.py, definicje.md, sql/*.sql
```

## 1. `rezerwo-app`

### Ustalenia

| # | Plik | Symbol | Dziś | Skutek zmiany początku tygodnia |
|---|---|---|---|---|
| A1 | `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.List` | Brak licznika. Nie wstrzykuje `TimeProvider`. Nie pobiera `offices.time_zone` (`RoomRow` nie ma strefy). | To jedyne miejsce, w którym reguła 06:00 ma zadziałać. Wymaga dołączenia strefy biura do zapytania i `TimeProvider`. Nowa logika, bez wpływu na inne trasy. |
| A2 | `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs` | `OccupancyWindow.ForOffice` | Tydzień od poniedziałku 00:00 czasu lokalnego (`.Date`, `DayOfWeek.Monday`). | Brak wywołań produkcyjnych (grep: tylko test). Ponowne użycie w REZ-101 bez zmiany da granice 00:00, czyli błędny wynik dla rezerwacji z poniedziałku 00:00–06:00 i dla zapytań wysłanych w tym oknie. |
| A3 | `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs` | `Office_local_midnight_rotates_the_bucket` | Asercja: kubek zmienia się o północy lokalnej (2026-12-13T23:00Z). | Jeśli `ForOffice` zostanie przestawione na 06:00, test nie przejdzie. Obie chwile (22:59:59Z i 23:00Z) trafią do tego samego tygodnia, więc `previous.End` ≠ `current.Start`, a `current.Start` = 2026-12-07T05:00Z. Test trzeba wtedy świadomie zmienić albo pozostawić `OccupancyWindow` bez zmian. Zmiana testu „żeby przeszedł” jest zakazana przez `AGENTS.md`. |
| A4 | `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `BookingExportKey.Build` | Klucz `{office}/{ISO-rok}/P{ISO-tydzień}` z lokalnej **daty** startu (poniedziałek 00:00). | Brak wywołań produkcyjnych. Gdyby eksport miał zgadzać się z licznikiem, rezerwacja z poniedziałku 00:00–06:00 trafi do innego tygodnia ISO niż w liczniku. |
| A5 | `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs` | `OccupancyCacheKey.ForOffice` | Kubek 7-dniowy od epoki 2025-01-06 (poniedziałek), na **dacie** lokalnej. | Brak wywołań. Wejście to `DateOnly`, więc nie wyrazi granicy 06:00. Bez skutku, dopóki nikt go nie użyje. |
| A6 | `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.Availability` + `FinanceWeek.LocalDay`/`FollowingMidnightUtc` | Okno dzienne (północ–północ) dla `GET /rooms/{id}/availability`. | Plan nie zmienia tej trasy. Zmiana początku tygodnia jej nie dotyczy. `HttpSmokeTests.Lisbon_room_availability_resolves_office_time_zone` sprawdza tylko kod 200. |
| A7 | `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs` | `SeedAsync` | Rezerwacje seedowe zaczynają się o 09/11/13/15 UTC (10:00–16:00 w Warszawie, 09:00–15:00 w Lizbonie zimą). | Żadna rezerwacja z seeda nie wypada w poniedziałek 00:00–06:00 lokalnie, więc na danych seedowych reguły 00:00 i 06:00 dają te same liczby. Testy REZ-101 muszą dodać własne rezerwacje graniczne, bo seed nie odróżni reguł. |
| A8 | `api/tests/Rezerwo.Api.Tests/ApiFactory.cs` | `ApiFactory.Clock` | `FakeTimeProvider` = 2026-12-01T09:00Z (wtorek). | Seed tworzy rezerwacje „nadchodzące” względem zegara z chwili startu. Domyślny zegar nie leży w oknie poniedziałek 00:00–06:00, więc nie testuje granicy. Test musi ustawić zegar przez `Clock.AdjustTime` (zgodnie z planem). |
| A9 | `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs` | `Seeded_http_endpoints_do_not_return_server_errors` | `GET /rooms` → 200. | Złamie się tylko wtedy, gdy nowa logika rzuci wyjątek (np. `FindSystemTimeZoneById`). Reguła tygodnia nie zmienia asercji. |
| A10 | `web/packages/api-client/src/index.ts` | `mapRoom`, typ `Room`, `ApiRoom` | `mapRoom` buduje nowy obiekt z jawnie wybranych pól. | Pole `weekly_booking_count` zostanie odrzucone, więc frontend i `index.test.ts` (`toEqual` na wynikach `getRooms`) się nie zmienią. Zgodne z zakresem (UI poza REZ-101). |
| A11 | `web/apps/admin/components/occupancy-caption.ts` | `occupancyCaption` | Zakres dat pon–niedz z **daty** biura. | Brak wywołań (grep). Dziś bez skutku. W przyszłym zadaniu UI podpis „14–20 gru” pokaże zły tydzień, jeśli zostanie wywołany z dzisiejszą datą w poniedziałek 00:00–06:00 (licznik będzie jeszcze dotyczył poprzedniego tygodnia). |
| A12 | `Bookings/RecurrenceSlot.cs` (`NextWeeklyOccurrence`), `Maintenance/AuditRetention.cs` (`CanDelete`), `Billing/BillingService.cs` (miesiąc `strftime('%Y-%m', starts_at_utc)`), `web/apps/booking/components/BookingPage.tsx` (`startOfToday`) | – | +7 dni / okno 28 dni / miesiąc UTC / północ przeglądarki. | Nie zależą od początku tygodnia. Bez wpływu. |

### Przypuszczenia

| # | Plik | Symbol | Przypuszczenie |
|---|---|---|---|
| A-P1 | `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek.LocalDay` | W DLL jest odwołanie do `get_DayOfWeek` (sprawdzone przez `strings`). Może to oznaczać, że `LocalDay` albo inna metoda przyciąga datę do poniedziałku. Sygnatura i zachowanie są niezweryfikowane (zgodnie ze sprzecznością 3 w planie). Do REZ-101 nie używać bez dekompilacji. |
| A-P2 | `RoomsController.List` | – | Sprawdzanie 06:00 tylko na granicy „ostatni poniedziałek” jest wrażliwe na moment zapytania. Najbardziej prawdopodobny błąd implementacji to wyznaczenie poniedziałku z **daty** lokalnej (jak w A2), a potem dodanie 6 h. Dla `now` = poniedziałek 00:00–05:59 da to tydzień, który jeszcze się nie zaczął. Przypadek wymaga testu z zegarem w tym oknie (plan go nie wymienia wprost). |

## 2. `../rezerwo-e2e`

### Ustalenia

| # | Plik | Symbol | Dziś | Skutek |
|---|---|---|---|---|
| E1 | `tests/api-rooms.spec.ts` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | `toEqual` na dokładnej, posortowanej liście 7 kluczy. | **Nie przejdzie po REZ-101** (dodatkowy klucz `weekly_booking_count`). Skutek pola, nie reguły tygodnia. Uruchamia się tylko przy ustawionym `REZERWO_API_URL` (`playwright.config.ts`, projekt `api`). Bez tej zmiennej `npm test` go pomija. |
| E2 | `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | Zegar 2026-12-13T23:00Z (pon 00:00 w Warszawie). Dwie rezerwacje (22:59:59Z, 23:00Z), oczekiwane `bookings_in_week: 1`. | Nieimportowany przez żaden spec. Według reguły 06:00 chwila 23:00Z należy jeszcze do tygodnia od 2026-12-07T05:00Z, więc obie rezerwacje są w tym samym tygodniu. Oczekiwana wartość wynosiłaby 2, nie 1. Używa też nazwy `bookings_in_week`, a nie `weekly_booking_count`. |
| E3 | `tests/fixtures/admin-kpi.json` | `nextGroupAt`, `summaryGroups` | Następna grupa zaczyna się `2027-01-04T00:00:00+01:00`. Format `RRRR-Pww` (tydzień ISO). | Nieimportowany. Granica 00:00 jest sprzeczna z regułą 06:00 (byłoby `2027-01-04T06:00:00+01:00`). |
| E4 | `tests/support/booking-summary.ts` | `ledgerBucket` | Poniedziałek z **daty** biura. | Nieimportowany. Dla rezerwacji z poniedziałku 00:00–06:00 da kubek nowego tygodnia, a reguła 06:00 – poprzedniego. |
| E5 | `tests/fixtures/dashboard-calendar.ts`, `finance-csv.ts`, `recurring-booking.ts` | `firstDayOfWeek: 1`, wiersze na datę poniedziałku, seria +7 dni | Granulacja dzienna. | Nie zależą od godziny początku tygodnia. Bez wpływu. |
| E6 | `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | – | Działają na danych przykładowych (`apiMode` = `mock`), sprawdzają nagłówki i liczbę wierszy. | Bez wpływu: UI nie pokazuje licznika, a nagłówki tabeli się nie zmieniają. |

### Przypuszczenia

| # | Plik | Przypuszczenie |
|---|---|---|
| E-P1 | `tests/fixtures/occupancy-response.ts`, `admin-kpi.json` | Fixture'y wyglądają na przygotowane pod przyszłe testy panelu managera (Story 1, „pokazanie liczby w panelu”). Jeśli ktoś je podłączy bez aktualizacji, testy będą sprawdzać regułę 00:00 i nazwę `bookings_in_week`, czyli będą sprzeczne z REZ-101. |
| E-P2 | `tests/fixtures/admin-kpi.json` | Format `P53`/`P01` odpowiada kluczowi z `BookingExportKey.Build` (A4). Prawdopodobnie opisuje ten sam eksport. Nie znalazłam kodu, który by to łączył. |

## 3. `../rezerwo-reports`

### Ustalenia

| # | Plik | Symbol | Dziś | Skutek |
|---|---|---|---|---|
| R1 | `raport_tygodniowy.py` | `_week_bounds`, `rows_for_report` | Tydzień od poniedziałku `time.min` (00:00) czasu biura. Liczy potwierdzone rezerwacje po `starts_at_utc`. Bez `--tydzien` bierze dzisiejszą **datę** lokalną. | Raport i licznik API będą się różnić w dwóch przypadkach. (a) Rezerwacja zaczyna się w poniedziałek 00:00–05:59 lokalnie: raport liczy ją w nowym tygodniu, API w poprzednim. (b) **Moment zapytania** w poniedziałek 00:00–05:59: raport pokazuje już nowy tydzień, API jeszcze poprzedni, więc różnice dotyczą wtedy wszystkich sal i wszystkich rezerwacji, nie tylko tych z okna 00–06. Plan opisuje tylko przypadek (a). |
| R2 | `definicje.md` | sekcje „Week”, „Bookings in a week”, „Field name in other systems” | Pon 00:00 – koniec niedzieli. Pole `bookings_in_week`. | Wprost sprzeczne z regułą 06:00 i z nazwą `weekly_booking_count`. Plan zapisał to jako świadomą decyzję. Wyrównanie należy do Story 1. |
| R3 | `tests/test_raport.py` | `test_report_shows_new_week_at_0030_on_monday_office_time` | O 00:30 w poniedziałek (2026-12-13T23:30Z) oczekuje 2. | Gdyby raport przejść na 06:00: o 00:30 trwa jeszcze tydzień od 12-07, więc rezerwacja 12-14T09:00Z (10:00 lokalnie) nie wejdzie. Wynik 1, **test nie przejdzie**. |
| R4 | `tests/test_raport.py` | `test_boundary_and_dst_week_end_are_local_boundaries` | Rezerwacja na 23:00Z (pon 00:00) poza tygodniem 12-07, oczekiwane 1. Analogicznie dla zmiany czasu 2026-03-29/30, oczekiwane 1. | Po przejściu na 06:00 obie rezerwacje z każdej pary należą do tego samego tygodnia. Wynik 2 i 2, **obie asercje nie przejdą**. |
| R5 | `tests/test_raport.py` | `test_report_uses_starts_not_created_at`, `test_cancelled_…`, `test_json_export_uses_bookings_in_week`, `test_report_without_active_rooms_prints_headers` | Rezerwacje o 09:00Z w dni robocze. | Bez wpływu: żadna rezerwacja nie wypada w oknie pon 00:00–06:00. |
| R6 | `sql/manager_digest.sql` | CTE `cutoff`, `booking_day_local` | Poniedziałek z `:local_today` i agregat dzienny `room_occupancy_day`. | Granulacja dzienna, więc nie da się wyrazić granicy 06:00 bez zmiany źródła danych. Tabeli `room_occupancy_day` nie ma w migracjach `rezerwo-app`. |
| R7 | `sql/office_utilization.sql` | `date_trunc('week', … AT TIME ZONE office_time_zone)` | Tydzień od poniedziałku 00:00. Składnia PostgreSQL na tabeli `booking_fact`. | Przy wyrównaniu musiałby przesunąć czas o 6 h przed obcięciem. Tabeli `booking_fact` nie ma w schemacie aplikacji. |
| R8 | `sql/room_history.sql` | `strftime('%Y-P%W', booking_day_local)` | Numer tygodnia SQLite `%W` (od poniedziałku, tydzień 00 przed pierwszym poniedziałkiem, **nie ISO**), granulacja dzienna. | Jak R6: nie wyrazi 06:00. Dodatkowo numeracja różni się od ISO z `BookingExportKey` (A4) i z `admin-kpi.json` (E3). |
| R9 | `exports/finance_partition.py` + `tests/test_export_contract.py` | `partition_key` | Okresy 7-dniowe od epoki 2025-01-06 (poniedziałek), na dacie. | Wejście to `date`, więc godzina nie ma znaczenia. Test bez wpływu. Wynik będzie się różnić od licznika tylko wtedy, gdy wywołujący poda lokalną datę rezerwacji z poniedziałku 00:00–06:00. |
| R10 | `exports/rolling_activity.py`, `sql/data_freshness.sql` | `last_week_activity`, `seen_last_week` | Okna kroczące 7 dni. | Nie zależą od początku tygodnia. Bez wpływu. |

### Przypuszczenia

| # | Plik | Przypuszczenie |
|---|---|---|
| R-P1 | `raport_tygodniowy.py` (`--tydzien`) | Po przejściu na 06:00 parametr „dowolny dzień tygodnia” staje się niejednoznaczny dla poniedziałku, bo data poniedziałku obejmuje dwa tygodnie finansowe. Trzeba będzie zdecydować, czy data poniedziałku oznacza tydzień zaczynający się o 06:00. |
| R-P2 | `sql/*.sql` | Pliki SQL odwołują się do tabel spoza schematu aplikacji (`room_occupancy_day`, `booking_fact`, `room_source`), a `office_utilization.sql` używa PostgreSQL. Prawdopodobnie zasila je inny system (hurtownia). Skutek zmiany zależy od tego, kto i jak buduje te tabele. Nie mogę tego zweryfikować w tym checkoutcie. |
| R-P3 | – | Złote reguły (godziny pracy 08:00–20:00) sprawiają, że przypadek R1(a) w praktyce wymaga danych spoza reguł. Przypadek R1(b) (moment zapytania) nie zależy od godzin pracy. Zajdzie np. przy automatycznym raporcie uruchamianym w nocy z niedzieli na poniedziałek. |

## Wnioski dla planu REZ-101

1. Dodać do kryteriów akceptacji przypadek zegara w poniedziałek 00:00–05:59 czasu lokalnego (np. 2026-12-14T04:30Z dla Warszawy). Licznik ma wtedy dotyczyć tygodnia od 2026-12-07T05:00Z (wniosek z A-P2 i R1(b)).
2. Nie używać `OccupancyWindow.ForOffice` i nie zmieniać `OccupancyWindowTests`. To osobna, istniejąca reguła 00:00 (A2, A3).
3. Zgłosić w PR, że `rezerwo-e2e/tests/api-rooms.spec.ts` wymaga aktualizacji listy pól (E1). To nie jest regresja, tylko zmiana kontraktu.
4. W zadaniu „zgodność z raportem” (Story 1) uwzględnić R1–R4, R6–R8 oraz fixture'y E2–E4.
