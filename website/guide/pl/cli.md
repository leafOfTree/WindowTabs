---
description: Wyświetl listę poleceń, uruchom polecenie według identyfikatora lub przywróć obszar roboczy w programie PowerShell.
---

# Uruchamianie poleceń w programie PowerShell

Otwórz program PowerShell w folderze z plikiem `WindowTabs.exe`. Poniższe polecenie wyświetla dostępne polecenia i ich identyfikatory.

```powershell
.\WindowTabs.exe --commands
```

Po `--command` wpisz identyfikator polecenia, które chcesz wykonać. Ten przykład przełącza na następną kartę w aktywnej grupie.

```powershell
.\WindowTabs.exe --command next-tab
```

Polecenia sterujące oknami dotyczą okna na pierwszym planie. Jeśli uruchomisz ten przykład w terminalu, polecenie zadziała na okno terminala. Aby przełączyć kartę w innym oknie, pozostaw je na pierwszym planie i uruchom polecenie za pomocą skrótu lub programu do obsługi skrótów klawiaturowych.

## Przywracanie obszaru roboczego lub uruchamianie kilku aplikacji naraz

Opcja `--workspaces` wyświetla nazwy zapisanych obszarów roboczych. W pierwszym przykładzie zastąp `Project A` nazwą obszaru, który chcesz przywrócić. Drugi przykład uruchamia Notatnik i Eksplorator plików oraz grupuje ich okna. Wybierz potrzebne polecenie. Oba uruchamiają też WindowTabs, jeśli program jeszcze nie działa.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Lista poleceń](./commands.md)
