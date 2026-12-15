# REZ-101: Tygodniowa liczba rezerwacji sal (plan zweryfikowany z kodem, bez LSP)

Wersja planu `.plans/REZ-101.md` sprawdzona z kodem na commicie `c1ed9b0`. Oryginał zostaje bez zmian.
Weryfikacja: czytanie kodu i grep, bez LSP i bez uruchamiania (w środowisku nie ma .NET SDK). Wszystko, co wymaga kompilacji albo uruchomienia, jest oznaczone jako **niezweryfikowane**.

Status: szkic do implementacji. Zatwierdzone 2026-12-15: reguła tygodnia od 06:00 i nazwa pola `weekly_booking_count`. Otwarte: autoryzacja licznika (patrz „Otwarte kwestie”).

## Zakres

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Rozszerz istniejący rekord `Room` (`api/src/Rezerwo.Api/Rooms/RoomModels.cs`). **Zweryfikowane:** `Room` jest używany tylko w `RoomsController.List`. `AdminRoomsController` zwraca `{ id }` albo `NoContent`, a nie `Room`. Rozszerzenie `Room` nie zmienia więc odpowiedzi administracyjnych.
Zachowaj aktywne sale bez pasujących rezerwacji i zwróć dla nich 0. Nieaktywne sale (np. seed: sala 6 „Bzura”) nadal nie pojawiają się na liście, bo zapytanie filtruje `is_active=1`.
Zachowaj filtr `officeId` (w SQL) i filtr `equipment` (w pamięci, `StringComparer.OrdinalIgnoreCase`).
Nie zmieniaj `GET /rooms/{id}/availability` ani innych tras. Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Granice tygodnia finansowego

Tydzień biura trwa od poniedziałku 06:00 czasu lokalnego biura (włącznie) do następnego poniedziałku 06:00 (wyłącznie). Strefa czasowa pochodzi z `offices.time_zone`. Rezerwacje potwierdzone liczymy według `starts_at_utc`.

Źródło: OpenWiki, wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week`.

Zmiana czasu nie wpływa na granice: w Europie czas zmienia się w niedzielę o 01:00 UTC, więc poniedziałek 06:00 nigdy nie trafia w „dziurę” ani w „podwójną” godzinę, a `TimeZoneInfo.ConvertTimeToUtc` daje jednoznaczny wynik.

## Weryfikacja kroków z oryginalnego planu

| # | Krok w `REZ-101.md` | Wynik | Uzasadnienie z kodu |
|---|---|---|---|
| 1 | Pobierz czas z `TimeProvider` | ✅ poprawny | `Program.cs` rejestruje `TimeProvider` jako singleton, a `ApiFactory` podmienia go na `FakeTimeProvider`. `RoomsController(Db db)` trzeba rozszerzyć o `TimeProvider time`. |
| 2 | Wyznacz granice tygodnia dla każdego biura | ✅ poprawny po korekcie | Wcześniejsza wersja zakładała, że `FinanceWeek.LocalDay` zwraca chwilę w UTC. Kod tego nie potwierdza. W `Availability` wynik `LocalDay(DateTimeOffset, TimeZoneInfo)` trafia do `FollowingMidnightUtc(day, zone)`, a dopiero ten wynik ma `.UtcDateTime`. To wskazuje, że `LocalDay` zwraca dzień lokalny. Biblioteka jest dostępna tylko jako `api/lib/Rezerwo.Finance.Weeks.dll`, więc sygnatury nie da się sprawdzić bez dekompilacji. Biblioteka nie zna też progu 06:00. **Nie używaj jej.** |
| 3 | Granice bez dodatkowego przeliczania strefy | ✅ poprawny | Granice trzymaj w UTC jako `DateTime` z `Kind=Utc`, tak jak robią to istniejące zapytania (`BookingService`, `Availability`). |
| 4 | Zlicz po `starts_at_utc` | ⚠️ wymaga uzupełnienia | `starts_at_utc` to kolumna `TEXT` (`001_init.up.sql`), więc porównanie jest leksykalne. Działa tylko wtedy, gdy parametr ma ten sam format co zapisane wartości. Aplikacja i seed zapisują daty jako parametry `DateTime`, a ich format nadaje `Microsoft.Data.Sqlite`. Parametry granic też przekazuj jako `DateTime` (`.UtcDateTime`), nigdy jako ręcznie złożony tekst ISO. Format zapisu w bazie (spacja zamiast `T`, brak `Z`) podaję na podstawie znajomości `Microsoft.Data.Sqlite`. **Niezweryfikowane uruchomieniem.** |
| 5 | Sale bez rezerwacji zwracają 0 | ✅ poprawny | Liczenie po stronie C# ze słownikiem `room_id → count` i wartością domyślną 0. |
| 6 | Mapowanie na `Room` w `List` | ✅ poprawny | `Room` jest rekordem pozycyjnym. Dodaj `int weekly_booking_count` jako ostatni parametr. Domyślna polityka nazw JSON (camelCase) nie zmienia nazw zaczynających się małą literą, co widać po istniejących polach `office_id` i `hourly_rate_minor`. |
| — | „Pobierz strefę przez projekcję `RoomRow`” (`REZ-101-changes.md`) | ⚠️ niepełny | `RoomRow` nie ma strefy czasowej. Trzeba dodać `JOIN offices` i kolumnę `time_zone` do zapytania i do rekordu `RoomRow`. |
| — | Pominięte w planie: test e2e | ❌ brak | `../rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza **dokładny** zestaw kluczy sali (`Object.keys(room).sort()`). Nowe pole złamie ten test. To zamierzona zmiana kontraktu, a nie regresja: test trzeba zaktualizować i opisać to w PR. |

## Kroki implementacji (poprawione)

1. **`RoomsController`**: zmień konstruktor na `RoomsController(Db db, TimeProvider time)`.
2. **Zapytanie o sale**: dodaj `JOIN offices o ON o.id = r.office_id` i kolumnę `o.time_zone`. Dodaj `string time_zone` do `RoomRow` (rekord `file`-scoped w tym samym pliku). Zachowaj warunki `officeId` i `is_active=1`.
3. **Filtr wyposażenia**: najpierw zastosuj go w pamięci tak jak dziś, a dopiero potem licz. Dzięki temu liczymy tylko sale, które trafią do odpowiedzi.
4. **Granice tygodnia**: dla każdej strefy (biura) wśród wyników:
   - `var local = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime;`
   - `var monday = local.Date.AddDays(-((7 + (int)local.DayOfWeek - (int)DayOfWeek.Monday) % 7)).AddHours(6);`
   - jeśli `local < monday`, to `monday = monday.AddDays(-7);` (poniedziałek przed 06:00 należy do poprzedniego tygodnia)
   - `start = TimeZoneInfo.ConvertTimeToUtc(monday, zone)`, `end = TimeZoneInfo.ConvertTimeToUtc(monday.AddDays(7), zone)`.

   Wydziel to do osobnej statycznej klasy obok `OccupancyWindow`, np. `Rooms/FinanceWeekWindow.cs`. Nie zmieniaj `OccupancyWindow`, bo liczy tydzień od północy i ma własny test.
5. **Liczenie**: dla każdego biura jedno zapytanie:
   `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND room_id IN @ids AND starts_at_utc >= @start AND starts_at_utc < @end GROUP BY room_id`
   Parametry `start` i `end` przekazuj jako `DateTime` z `Kind=Utc`. Dapper rozwija `IN @ids`. Biura są dwa, więc wystarczą dwa zapytania.
6. **Mapowanie**: `new Room(..., counts.GetValueOrDefault(id))`.
7. **E2E**: dopisz `"weekly_booking_count"` do oczekiwanej listy kluczy w `../rezerwo-e2e/tests/api-rooms.spec.ts`. Lista jest posortowana, więc nowy klucz trafia na koniec, po `"office_id"`.

## Testy (`api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`)

### Co trzeba wiedzieć o `ApiFactory` i seedzie

- Każda instancja `ApiFactory` ma osobny plik SQLite (`rezerwo-testing-<guid>.db`). Dane są więc izolowane między testami, ale **każda baza dostaje seed**.
- Seed uruchamia się przy starcie hosta, czyli przy pierwszym `CreateClient()`. Używa wtedy `Clock` (`SqliteExtensions.SeedAsync`). Tworzy:
  - rezerwacje historyczne w poprzednim miesiącu (sale 1–4, co dziesiąta anulowana) i 4 rezerwacje w sali 6,
  - **20 nadchodzących rezerwacji od następnego dnia** po `now`, w salach 1–5 (Warszawa), o 09/11/13/15 UTC. Sale lizbońskie (7–9) nie dostają rezerwacji z seeda.
- Domyślny zegar to `2026-12-01T09:00:00Z` (wtorek). Seed wstawiłby wtedy rezerwacje na 2–6 grudnia, czyli w bieżącym tygodniu, i zawyżył liczniki sal warszawskich.

### Ustawienie zegara

Wywołaj `app.Clock.AdjustTime(DateTimeOffset.Parse("2026-11-29T12:00:00Z"))` (niedziela) **przed** pierwszym `CreateClient()`:
- Nadchodzące rezerwacje z seeda zaczynają się w poniedziałek 30.11 o 09:00 UTC, czyli po końcu tygodnia w obu biurach.
- Rezerwacje historyczne z seeda wypadają w październiku.
- Bieżący tydzień zawiera więc tylko rezerwacje dodane przez test. To spełnia warunek z oryginalnego planu: zegar ustawiony na chwilę wcześniejszą niż domyślna data w fabryce.

`FakeTimeProvider.SetUtcNow` nie pozwala cofnąć czasu, a `AdjustTime` pozwala. Wybór `AdjustTime` jest więc właściwy. Metoda powinna być dostępna w `Microsoft.Extensions.TimeProvider.Testing` 9.10.0 (wersja z `.csproj`). **Niezweryfikowane kompilacją.**

Granice dla tego zegara:

| Biuro | Początek (UTC, włącznie) | Koniec (UTC, wyłącznie) |
|---|---|---|
| Warszawa (sale 1–5) | 2026-11-23T05:00:00Z | 2026-11-30T05:00:00Z |
| Lizbona (sale 7–9) | 2026-11-23T06:00:00Z | 2026-11-30T06:00:00Z |

### Dane testowe

Wstaw rezerwacje bezpośrednio do pliku SQLite fabryki. Ścieżkę odczytaj z `app.Services.GetRequiredService<Db>().ConnectionString` i wstawiaj przez Dapper z parametrami `DateTime` (`Kind=Utc`). Nie przez `POST /bookings`, bo chwile graniczne (np. 06:00 lokalnie) łamią złotą regułę 3 (godziny pracy 08:00–20:00) i API by je odrzuciło. Wymagane kolumny: `room_id, organizer_id, cost_center_id, title, attendees_count, starts_at_utc, ends_at_utc, status, cost_minor, created_at_utc`.

| Sala | Start (UTC) | Status | Oczekiwanie |
|---|---|---|---|
| 1 Wisła (WAW) | 2026-11-23T05:00Z | confirmed | liczona (początek tygodnia) |
| 1 Wisła (WAW) | 2026-11-30T05:00Z | confirmed | nieliczona (koniec tygodnia) |
| 1 Wisła (WAW) | 2026-11-23T04:59Z | confirmed | nieliczona (poniedziałek 05:59 lokalnie, poprzedni tydzień) |
| 2 Odra (WAW) | 2026-11-22T22:00Z – 2026-11-23T06:00Z | confirmed | nieliczona (zaczęła się przed tygodniem, tylko na niego nachodzi) |
| 2 Odra (WAW) | 2026-11-25T10:00Z | cancelled | nieliczona |
| 3 Warta (WAW) | 2026-11-23T05:30Z | confirmed | liczona (06:30 w Warszawie) |
| 7 Tejo (LIS) | 2026-11-23T05:30Z | confirmed | nieliczona (05:30 w Lizbonie, poprzedni tydzień) |
| 7 Tejo (LIS) | 2026-11-23T06:00Z | confirmed | liczona (początek tygodnia) |
| 7 Tejo (LIS) | 2026-11-30T06:00Z | confirmed | nieliczona (koniec tygodnia) |

Ta sama chwila 05:30Z jest liczona w Warszawie i nieliczona w Lizbonie. To sprawdza osobne granice tygodnia dla każdego biura.

### Kryteria akceptacji

- Odpowiedź czytana jako `JsonElement[]`, tak jak w `HttpSmokeTests`, bez nowego typu odpowiedzi C#.
- `GET /rooms` (nagłówek `X-User-Id: 1`) zwraca dokładnie sale `1,2,3,4,5,7,8,9` (bez nieaktywnej sali 6) z licznikami `1→1, 2→0, 3→1, 4→0, 5→0, 7→1, 8→0, 9→0`.
- `GET /rooms?officeId=2` zwraca tylko `7,8,9` z tymi samymi licznikami.
- `GET /rooms?equipment=TABLICA` zwraca sale `1,2,3,8` z licznikami `1,0,1,0`. Wielkie litery w parametrze sprawdzają filtr bez rozróżniania wielkości liter.
- Każda sala ma pole `weekly_booking_count` jako liczbę całkowitą.
- `GET /rooms/{id}/availability` nie zawiera `weekly_booking_count` (sprawdzenie, że zmieniła się tylko trasa `GET /rooms`).
- Istniejące testy (`HttpSmokeTests`, `OccupancyWindowTests` i pozostałe) przechodzą bez zmian.
- `./check.sh api` przechodzi (niezweryfikowane, w tym środowisku nie ma SDK).

## Lista zmian w plikach (poprawiona)

- `api/src/Rezerwo.Api/Rooms/RoomModels.cs`: dodaj `int weekly_booking_count` na końcu `Room`.
- `api/src/Rezerwo.Api/Rooms/RoomsController.cs`: wstrzyknij `TimeProvider`, dodaj `JOIN offices` i `time_zone` w `RoomRow`, policz rezerwacje dla każdego biura i zmapuj je. Nie zmieniaj `Availability`.
- `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` (nowy): granice tygodnia od 06:00 dla podanej strefy.
- `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (nowy): testy HTTP opisane wyżej. Opcjonalnie dodaj jednostkowy test `FinanceWeekWindow` (poniedziałek 05:59 i 06:00 lokalnie, styl jak `OccupancyWindowTests`).
- `../rezerwo-e2e/tests/api-rooms.spec.ts`: dodaj `"weekly_booking_count"` do oczekiwanych kluczy.

## Otwarte kwestie

1. **Autoryzacja (nowa, niewykryta w oryginale).** Reguła 9 epiku `tickets/REZ-100.md` mówi, że liczniki sali widzi tylko office manager biura i administrator, „także przy odczycie przez API”. `RoomsController` nie ma `[Authorize]`, a zarówno test smoke, jak i e2e wywołują `GET /rooms` jako pracownik (`X-User-Id: 1`, rola `employee`). Bilet `tickets/REZ-101.md` nic o tym nie mówi. Do decyzji: czy w REZ-101 ukrywać lub zerować licznik dla pracowników, czy zostawić to na później.
2. **Zgodność z `rezerwo-reports`.** Raport liczy tydzień od północy i nazywa pole `bookings_in_week`. Rozstrzygnięte na rzecz OpenWiki i `weekly_booking_count`. Wyrównanie należy do Story 1 i jest poza zakresem REZ-101.
3. **Sygnatura `FinanceWeek.LocalDay`**: niezweryfikowana. Ten plan z niej nie korzysta.
