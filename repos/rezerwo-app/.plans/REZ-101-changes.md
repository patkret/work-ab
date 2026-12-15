# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez projekcję `RoomRow`. Wyznacz granice tygodnia: od poniedziałku 06:00 czasu lokalnego biura włącznie do następnego poniedziałku 06:00 wyłącznie (źródło: OpenWiki `openwiki/week-policy.md`, sekcja `finance-week`). Przelicz je na UTC i porównaj bezpośrednio z `starts_at_utc`. Nie zakładaj, że `FinanceWeek.LocalDay` zwraca chwilę w UTC (niezweryfikowane, patrz `.plans/REZ-101.md`, „Sprzeczności do rozstrzygnięcia”). Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
