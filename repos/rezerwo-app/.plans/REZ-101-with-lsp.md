# REZ-101: Tygodniowa liczba rezerwacji sal (plan zweryfikowany z kodem i LSP)

Wersja planu oparta na `.plans/REZ-101-without-lsp.md`, uzupełniona o wyniki LSP: `csharp-ls` w kontenerze `dotnet` z `compose.yml` warsztatu, commit `c1ed9b0`. Pliki `.plans/REZ-101.md` i `.plans/REZ-101-without-lsp.md` zostają bez zmian, żeby dało się porównać wersje.

Status: szkic do implementacji. Zatwierdzone 2026-12-15: reguła tygodnia od 06:00 i nazwa pola `weekly_booking_count`. Otwarte: autoryzacja licznika (patrz „Otwarte kwestie”).

## Co wniosło LSP

Biblioteka `Rezerwo.Finance.Weeks` (`api/lib/Rezerwo.Finance.Weeks.dll`) zdekompilowana przez `csharp-ls` (żądania `textDocument/definition` i `csharp/metadata`):

```csharp
public static class FinanceWeek
{
    public static DateTimeOffset FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)
        => TimeZoneInfo.ConvertTimeToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);

    public static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    public static (DateTime start, DateTime endExclusive) Bounds(DateOnly date, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone, "zone");
        DateTime item = date.AddDays((0 - (date.DayOfWeek + 6)) % 7).ToDateTime(new TimeOnly(6, 0));
        return (start: item, endExclusive: item.AddDays(7.0));
    }
}
```

Miejsca użycia: tylko `RoomsController.Availability` (`RoomsController.cs:61-62`: `LocalDay` i `FollowingMidnightUtc`). `Bounds` nie jest nigdzie używana. Narzędzie w kontenerze nie obsługuje „znajdź odwołania”, więc użycia znalazłam grepem, a każde potwierdziłam przez „przejdź do definicji”.

| Ustalenie | `REZ-101.md` | `REZ-101-without-lsp.md` | Stan faktyczny (LSP) |
|---|---|---|---|
| Typ wyniku `LocalDay` | „chwila w UTC typu `DateTime`” ❌ | „najpewniej dzień lokalny”, niezweryfikowane | `DateOnly` |
| Gotowa reguła tygodnia od 06:00 | nieznana | „biblioteka nie zna progu 06:00” ❌ | `Bounds` liczy tydzień od poniedziałku 06:00 |
| Strefa w wyniku `Bounds` | — | — | **czas lokalny** (`Kind=Unspecified`). `zone` jest tylko sprawdzany pod kątem `null` i nie służy do przeliczenia |

## Zakres

Bez zmian względem `REZ-101-without-lsp.md`:
- Pole `weekly_booking_count` (liczba całkowita) w rekordzie `Room`, zwracane tylko przez `GET /rooms`. `Room` nie jest używany w innych trasach, więc odpowiedzi administracyjne się nie zmieniają.
- Aktywne sale bez pasujących rezerwacji zwracają 0. Nieaktywne sale nadal nie pojawiają się na liście.
- Filtr `officeId` działa w SQL, a filtr `equipment` w pamięci, bez rozróżniania wielkości liter.
- `Availability` i pozostałe trasy bez zmian. Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Granice tygodnia finansowego

Tydzień trwa od poniedziałku 06:00 czasu lokalnego biura (włącznie) do następnego poniedziałku 06:00 (wyłącznie). Strefa czasowa pochodzi z `offices.time_zone`. Liczymy po `starts_at_utc`.
Źródło reguły: OpenWiki, wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week`. Implementacja jest dostępna jako `FinanceWeek.Bounds` (z zastrzeżeniami niżej).

## Kroki implementacji

1. **`RoomsController`**: zmień konstruktor na `RoomsController(Db db, TimeProvider time)`. `TimeProvider` jest już zarejestrowany w `Program.cs`.
2. **Zapytanie o sale**: dodaj `JOIN offices o ON o.id = r.office_id` i kolumnę `o.time_zone`. Dodaj `string time_zone` do `RoomRow`.
3. **Filtr wyposażenia**: zostaw go w pamięci, przed liczeniem.
4. **Granice tygodnia**: użyj `FinanceWeek.Bounds`, zamkniętej w małej klasie pomocniczej, np. `Rooms/FinanceWeekWindow.cs`:

   ```csharp
   public static (DateTime StartUtc, DateTime EndUtc) ForOffice(DateTimeOffset now, TimeZoneInfo zone)
   {
       var localNow = TimeZoneInfo.ConvertTime(now, zone).DateTime;
       var (start, end) = FinanceWeek.Bounds(DateOnly.FromDateTime(localNow), zone);
       if (localNow < start)                                   // poniedziałek przed 06:00
           (start, end) = FinanceWeek.Bounds(DateOnly.FromDateTime(localNow).AddDays(-1), zone);
       return (TimeZoneInfo.ConvertTimeToUtc(start, zone),     // Bounds zwraca czas lokalny
               TimeZoneInfo.ConvertTimeToUtc(end, zone));
   }
   ```

   Dwie pułapki `Bounds`, które ta klasa zamyka:
   - **Czas lokalny, a nie UTC.** Bez `ConvertTimeToUtc` granice w Warszawie przesuną się zimą o godzinę, a latem o dwie. `ToDateTime` zwraca `Kind=Unspecified`, więc `ConvertTimeToUtc(x, zone)` zadziała bez wyjątku.
   - **Dzień zamiast chwili.** W poniedziałek o 05:59 `Bounds` dla tego dnia zwraca początek tygodnia późniejszy niż „teraz”. Trzeba wtedy podać poprzedni dzień.

   Nie zmieniaj `OccupancyWindow`, bo liczy tydzień od północy i ma własny test. Nie używaj `LocalDay` + `FollowingMidnightUtc`, bo te metody liczą dobę, a nie tydzień.
5. **Liczenie**: dla każdego biura jedno zapytanie:
   `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND room_id IN @ids AND starts_at_utc >= @start AND starts_at_utc < @end GROUP BY room_id`
   Parametry `start` i `end` przekazuj jako `DateTime` (`Kind=Utc`), tak jak istniejące zapytania. `starts_at_utc` to kolumna `TEXT` porównywana leksykalnie, więc format parametru musi być taki sam jak format zapisu. Nie składaj dat ręcznie jako tekstu.
6. **Mapowanie**: `new Room(..., counts.GetValueOrDefault(id))`.
7. **E2E**: dodaj `"weekly_booking_count"` do posortowanej listy kluczy w `../rezerwo-e2e/tests/api-rooms.spec.ts`. To zamierzona zmiana kontraktu, którą trzeba opisać w PR.

## Testy

### Test jednostkowy `FinanceWeekWindow` (nowy, wynika z LSP)

W stylu `OccupancyWindowTests`. Sprawdza obie pułapki `Bounds` bez HTTP:
- Warszawa, `2026-11-23T04:59:59Z` (poniedziałek 05:59:59 lokalnie): początek `2026-11-16T05:00:00Z`, koniec `2026-11-23T05:00:00Z`.
- Warszawa, `2026-11-23T05:00:00Z` (poniedziałek 06:00 lokalnie): początek `2026-11-23T05:00:00Z`. Poprzedni koniec równa się bieżącemu początkowi.
- Lizbona, ta sama chwila `2026-11-23T05:30:00Z`: tydzień od `2026-11-16T06:00:00Z` (w Warszawie od `2026-11-23T05:00:00Z`).
- Warszawa w czasie letnim, np. `2026-07-13T04:00:00Z` (poniedziałek 06:00, UTC+2): początek `2026-07-13T04:00:00Z`. Sprawdza, że wynik jest przeliczany na UTC.

### Test HTTP `WeeklyRoomCountTests.cs`

Bez zmian względem `REZ-101-without-lsp.md`:
- `app.Clock.AdjustTime(2026-11-29T12:00:00Z)` (niedziela) **przed** pierwszym `CreateClient()`. Seed uruchamia się przy starcie hosta, więc jego rezerwacje wypadają wtedy poza tydzień 23–30.11.
- Rezerwacje wstawiane bezpośrednio do SQLite fabryki (Dapper, parametry `DateTime`), bo chwile graniczne łamią złotą regułę 3 i `POST /bookings` by je odrzucił.
- Granice: Warszawa od `2026-11-23T05:00Z` do `2026-11-30T05:00Z`, Lizbona od `2026-11-23T06:00Z` do `2026-11-30T06:00Z`.
- Dane i oczekiwane liczniki: tabela „Dane testowe” w `REZ-101-without-lsp.md`. Wynik: `1→1, 2→0, 3→1, 4→0, 5→0, 7→1, 8→0, 9→0`. Z `officeId=2`: `7,8,9`. Z `equipment=TABLICA`: `1,2,3,8`.
- `GET /rooms/{id}/availability` nie zawiera nowego pola. Istniejące testy przechodzą bez zmian.

Niezweryfikowane: kompilacja, dostępność `FakeTimeProvider.AdjustTime` w 9.10.0 i wynik `./check.sh api`. Lokalnie nie ma SDK. Można to sprawdzić w kontenerze `dotnet`.

## Lista zmian w plikach

- `api/src/Rezerwo.Api/Rooms/RoomModels.cs`: dodaj `int weekly_booking_count` na końcu `Room`.
- `api/src/Rezerwo.Api/Rooms/RoomsController.cs`: wstrzyknij `TimeProvider`, dodaj `JOIN offices` i `time_zone` w `RoomRow`, policz rezerwacje dla każdego biura i zmapuj je. Nie zmieniaj `Availability`.
- `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` (nowy): klasa pomocnicza wokół `FinanceWeek.Bounds` (przeliczenie na UTC i poprawka dla poniedziałku przed 06:00).
- `api/tests/Rezerwo.Api.Tests/FinanceWeekWindowTests.cs` (nowy): test jednostkowy granic.
- `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (nowy): test HTTP.
- `../rezerwo-e2e/tests/api-rooms.spec.ts`: dodaj nowy klucz.

## Otwarte kwestie

1. **Autoryzacja.** Reguła 9 epiku `tickets/REZ-100.md` mówi, że liczniki widzi tylko office manager biura i administrator, także przez API. `GET /rooms` nie ma `[Authorize]` i jest wywoływany jako pracownik w testach smoke i e2e. `tickets/REZ-101.md` tego nie rozstrzyga.
2. **Zgodność z `rezerwo-reports`.** Raport liczy od północy i używa pola `bookings_in_week`. Rozstrzygnięte na rzecz OpenWiki i `weekly_booking_count`. Wyrównanie należy do Story 1.
3. **Przenoszenie `Bounds` do Pythona.** Wzór `(0 - (date.DayOfWeek + 6)) % 7` działa tylko dzięki temu, że w C# reszta z dzielenia liczby ujemnej jest ujemna. W Pythonie `%` zwraca wynik nieujemny i ten sam zapis da zły dzień. Uwaga na przyszłość dla wyrównania raportu.
