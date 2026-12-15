# REZ-101: Porównanie planów bez LSP i z LSP

Porównywane pliki:
- `.plans/REZ-101-without-lsp.md`: weryfikacja planu przez czytanie kodu i grep.
- `.plans/REZ-101-with-lsp.md`: ta sama weryfikacja uzupełniona o `csharp-ls` w kontenerze `dotnet` (definicje i dekompilacja `Rezerwo.Finance.Weeks.dll`).

Punkt odniesienia: `.plans/REZ-101.md` (oryginał). Kod na commicie `c1ed9b0`.

Oba plany zgadzają się co do zakresu, reguły tygodnia (OpenWiki, `openwiki/week-policy.md`, sekcja `finance-week`), testu HTTP i otwartych kwestii. Różnią się tym, skąd biorą granice tygodnia i na ile pewne są ich założenia.

## Różnice

| Obszar | `without-lsp` | `with-lsp` |
|---|---|---|
| Źródło wiedzy o `FinanceWeek` | grep i wnioski z wywołania w `Availability` | zdekompilowany kod przez `csharp-ls` |
| `LocalDay` | „sugeruje dzień lokalny”, niezweryfikowane | potwierdzone: `DateOnly` |
| `Bounds` | nieznana, bo nikt jej nie wywołuje, więc grep jej nie znalazł | znana: tydzień od poniedziałku 06:00, wynik w czasie lokalnym (`Kind=Unspecified`) |
| Wniosek o bibliotece | „nie zna progu 06:00, nie używaj” ❌ | „zna 06:00, użyj przez klasę pomocniczą” ✅ |
| Krok 4: granice tygodnia | własne obliczenie: najbliższy poniedziałek + 6 h, cofnięcie o tydzień, przeliczenie na UTC | `Bounds` + przeliczenie na UTC + poprawka dla poniedziałku przed 06:00 |
| Klasa `FinanceWeekWindow` | opcjonalna, z własną logiką | z założenia cienka nakładka na `Bounds` |
| Testy jednostkowe granic | „opcjonalnie”, 2 przypadki (05:59 / 06:00) | wymagane, 4 przypadki: dochodzą dwie strefy w tej samej chwili i czas letni |
| Lista zmian w plikach | 5 pozycji | 6 pozycji (dochodzi `FinanceWeekWindowTests.cs`) |
| Otwarte kwestie | autoryzacja, raport, sygnatura `LocalDay` | autoryzacja, raport, przenoszenie `%` do Pythona. Sprawa sygnatury `LocalDay` jest zamknięta |

## Wspólne ustalenia (trafne już bez LSP)

- Oryginał błędnie zakładał, że `LocalDay` zwraca chwilę w UTC.
- `RoomRow` nie ma strefy czasowej, potrzebny jest `JOIN offices`.
- `../rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza dokładny zestaw kluczy sali i wymaga aktualizacji.
- Seed zawyża liczniki przy domyślnym zegarze. Rozwiązanie: `Clock.AdjustTime` na niedzielę 2026-11-29 przed pierwszym `CreateClient()`.
- Rezerwacje graniczne trzeba wstawiać bezpośrednio do SQLite (złota reguła 3).
- `starts_at_utc` jest porównywany jako tekst, więc parametry przekazujemy jako `DateTime`, a nie ręcznie złożony tekst.
- Reguła 9 epiku REZ-100 (autoryzacja liczników) nie jest uwzględniona w `GET /rooms`.

## Ocena

- Przy błędach widocznych w kodzie aplikacji bez LSP i z LSP wyszło to samo. Grep i czytanie kodu wystarczyły, bo te problemy były w plikach źródłowych.
- LSP było potrzebne tylko przy bibliotece dostępnej jako DLL. Plan bez LSP popełnił tam jedyny merytoryczny błąd („biblioteka nie zna 06:00”) i przegapił gotową metodę `Bounds`.
- Oba plany prowadzą do poprawnego wyniku. Plan bez LSP powiela logikę, która już istnieje w bibliotece. Plan z LSP korzysta z niej i dokumentuje jej dwie pułapki: wynik w czasie lokalnym oraz dzień zamiast chwili.
- Plan bez LSP oznaczył sygnaturę `LocalDay` jako „niezweryfikowaną”. Dzięki temu było wiadomo, którą część sprawdzić przez LSP.

## Wnioski na przyszłość

- Grep znajduje tylko to, co jest użyte w kodzie. LSP pokazuje to, co biblioteka udostępnia. Przy zależnościach dostępnych tylko jako skompilowane pliki warto sprawdzić publiczne API przez LSP, zanim plan zacznie pisać logikę od zera.
- Narzędzie `csharp-definition` w kontenerze obsługuje tylko „przejdź do definicji”, a nie „znajdź odwołania”. Miejsca użycia trzeba nadal szukać grepem.
