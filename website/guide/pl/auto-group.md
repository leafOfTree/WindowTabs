---
description: Grupuj automatycznie nowe okna Eksploratora i sprawdź, kiedy reguły dla wielu aplikacji mają pierwszeństwo.
---

# Automatyczne grupowanie okien tej samej aplikacji

1. Otwórz Eksplorator plików. W sekcji **Ustawienia → Reguły aplikacji** zaznacz **Automatyczne grupowanie** w wierszu `explorer.exe`. Pole **Karty** również zostanie zaznaczone. Po włączeniu samych kart okna pozostaną osobno, chyba że połączy je reguła.
2. Otwórz drugie okno Eksploratora na tym samym pulpicie wirtualnym. Otwarcie nowej karty w samym Eksploratorze nie uruchomi grupowania. Tę funkcję możesz też włączyć lub wyłączyć, klikając kartę WindowTabs prawym przyciskiem myszy i wybierając **Automatycznie grupuj okna**.

<GuideScreenshot kind="auto" caption="W angielskiej wersji dla Eksploratora zaznaczono Tabs (Karty) i Auto-group (Automatyczne grupowanie), a dla Notatnika tylko Tabs." />

<ProductDemo kind="auto-group" label="Okna Eksploratora trafiają do wspólnej grupy. Animację przejścia dodano do filmu, aby pokazać efekt grupowania." />

## Do której grupy trafi okno? {#priority}

1. Po ponownym uruchomieniu WindowTabs najpierw próbuje przywrócić poprzednie grupy nadal otwartych okien. W przypadku nowych okien pasujące [reguły dla wielu aplikacji](./rules.md) mają pierwszeństwo przed grupowaniem automatycznym.
2. Gdy opcja **Automatyczne grupowanie** jest włączona, pozostałe nowe okna trafiają do automatycznej grupy tej aplikacji na tym samym pulpicie wirtualnym. Jeśli takiej grupy jeszcze nie ma, pierwsze okno tworzy nową. Grupy utworzone ręcznie pozostają osobno.
3. Gdy jest włączona reguła **Wszystkie okna**, wiersz aplikacji jest nieaktywny, ale program zachowuje ustawienia. Aby je zmienić, dodaj do reguły warunek, np. dotyczący tytułu okna, lub wyłącz regułę.

## Następne kroki {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Grupowanie okien różnych aplikacji za pomocą reguły</strong><span>Połącz okna różnych aplikacji w jedną grupę za pomocą reguły.</span></a>
<a href="./edit.html"><strong>Edytowanie grup</strong><span>Przenieś okna między grupami i zapisz nowy układ.</span></a>
</div>
