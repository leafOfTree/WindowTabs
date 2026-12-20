---
description: Połącz okna różnych aplikacji w jedną grupę za pomocą reguły.
---

# Grupowanie okien różnych aplikacji za pomocą reguły

1. Przejdź do sekcji **Ustawienia → Reguły aplikacji → Grupy wielu aplikacji** i kliknij **Dodaj grupę**. Dodaj aplikacje przyciskiem **+** w wierszu grupy.
2. Dla każdej dodanej aplikacji domyślnie wybrana jest opcja **Wszystkie okna**. Kliknij nazwę aplikacji w grupie, aby ograniczyć wybór okien. Zmiany obowiązują od razu i mogą przenieść otwarte już okna. Grupy utworzone ręcznie pozostają bez zmian.

<GuideScreenshot kind="cross" caption="W angielskiej wersji kliknięcie notepad.exe otwiera listę warunków. Obecnie wybrana jest opcja All windows (Wszystkie okna)." />

Aby na przykład zgrupować okna jednego projektu, wybierz **Tytuł okna…**, potem **Zawiera** i wpisz `Atlas`. Ustaw warunek osobno dla każdej aplikacji, której okna chcesz filtrować. Wpisz po jednej wartości w każdym wierszu. Wystarczy dopasowanie do dowolnego wiersza. Wielkość liter nie ma znaczenia.

<GuideDiagram kind="rule" caption="Warunek dotyczący tytułu Atlas łączy oba okna Atlas. Okno Notes pozostaje poza grupą." />

Opcja **Tytuł karty…** uwzględnia tytuł wyświetlany na karcie, również po jego zmianie. Opcja **Klasa okna…** przydaje się, gdy tytuł okna często się zmienia. Opcja **Wiersz polecenia…** sprawdza tylko argumenty uruchomienia i pomija ścieżkę do programu.

WindowTabs stosuje pierwszy spełniony warunek dla danej aplikacji. Jeśli żaden nie pasuje, sprawdza regułę **Wszystkie okna**, a następnie ustawienie [automatycznego grupowania](./auto-group.md).

## Okno trafiło do niewłaściwej grupy {#troubleshooting}

- Jeśli są to okna jednej aplikacji, sprawdź **Automatycznie grupuj okna** w menu karty.
- Jeśli okna pochodzą z różnych aplikacji, sprawdź reguły w sekcji **Grupy wielu aplikacji** i listę **Grupy utworzone ręcznie** poniżej. Polecenie **Rozgrupuj** usuwa zapis grupy utworzonej ręcznie i rozdziela okna bez ich zamykania.
- Po zmianie reguły otwórz nowe okno, aby ją sprawdzić. Okno już należące do grupy oddzielisz, przeciągając jego kartę poza pasek.

## Następne kroki {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Zapisywanie i przywracanie obszaru roboczego</strong><span>Przywróć zapisane grupy okien i ich położenie.</span></a>
<a href="./edit.html"><strong>Edytowanie grup</strong><span>Przenieś okna między grupami i zapisz nowy układ.</span></a>
</div>
