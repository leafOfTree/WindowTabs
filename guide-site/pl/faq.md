# Najczęstsze pytania

## Dlaczego okno nie ma paska kart?

Najedź na krawędź, przy której zwykle jest pasek, aby sprawdzić, czy został [automatycznie ukryty](./appearance.md#troubleshooting). Jeśli nadal go nie widać, upewnij się, że [karty są włączone dla tej aplikacji](./app-tabs.md). Sprawdź zwykłe okno. Okna dialogowe nie mają kart.

## Dlaczego po upuszczeniu nic się nie dzieje?

Aby połączyć okna, przeciągnij **kartę WindowTabs nad oknem** na pasek kart drugiego okna. Aby [podzielić widok](./split.md#drag), zatrzymaj kartę tuż przy krawędzi wewnątrz okna i puść dopiero po rozwinięciu podglądu. Jeśli przeciągasz plik, sprawdź uprawnienia. Windows blokuje upuszczanie plików ze zwykłej aplikacji do aplikacji uruchomionej jako administrator.

## Dlaczego jedna grupa ma kilka przycisków na pasku zadań? {#taskbar-buttons}

Sprawdź, czy [grupowanie ikon](./taskbar.md) jest włączone. Jeśli tak, sprawdź, czy WindowTabs i aplikacje w grupie działają z tymi samymi uprawnieniami. Jeżeli tylko WindowTabs działa jako administrator, zamknij go i uruchom normalnie. [Zgłoszenie na GitHubie nr 84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Jak używać gestów tylko w Eksploratorze plików? {#explorer-gestures}

W [ustawieniach gestów](./gestures.md) wyłącz **Wszędzie**. Dodaj gesty do Eksploratora (`explorer.exe`) i pozostaw włączoną tylko tę aplikację. Jeśli przeciągania prawym przyciskiem potrzebujesz tylko w Photoshopie, pozostaw **Wszędzie** włączone i wyłącz wpis Photoshopa. [Zgłoszenie na GitHubie nr 125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Jak zachować skróty Ctrl+cyfra dla mojej aplikacji? {#number-shortcuts}

Uaktywnij okno aplikacji i otwórz [paletę poleceń](./palette.md). Wyłącz **Przełączaj karty według numeru w tej aplikacji**. Skróty numeryczne nadal działają w innych aplikacjach. [Zgłoszenie na GitHubie nr 5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Inne pytania

[Skrót nie działa](./shortcuts.md#troubleshooting) · [Brakuje okien po przywróceniu obszaru roboczego](./workspace.md)

## Jak zgłosić problem?

Otwórz **Ustawienia → Pomoc techniczna**. W sekcji **Raport diagnostyczny** wybierz **Kopiuj raport w formacie JSON**. Dołącz go do [zgłoszenia na GitHubie](https://github.com/leafOfTree/WindowTabs/issues). Opisz wykonane kroki, oczekiwany wynik i to, co faktycznie się wydarzyło.
