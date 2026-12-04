# Uruchamiaj polecenia w PowerShell

Otwórz PowerShell w folderze z plikiem `WindowTabs.exe`. Aby wyświetlić dostępne polecenia i ich identyfikatory, wpisz:

```powershell
.\WindowTabs.exe --commands
```

Gdy WindowTabs jest uruchomiony, możesz wywołać polecenie za pomocą identyfikatora. Ten przykład przełącza na następną kartę:

```powershell
.\WindowTabs.exe --command next-tab
```

Polecenie działa na oknie na pierwszym planie. Jeśli wpisujesz je w terminalu, tym oknem jest terminal. Aby wykonać polecenie na innym aktywnym oknie, przypisz je do skrótu lub użyj programu do obsługi skrótów klawiaturowych.

## Przywróć obszar roboczy lub uruchom kilka aplikacji razem

Zastąp `Project A` nazwą zapisanego obszaru. Drugi przykład uruchamia oba programy i grupuje ich okna. Obie opcje w razie potrzeby uruchamiają też WindowTabs.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Lista poleceń](./commands.md)
