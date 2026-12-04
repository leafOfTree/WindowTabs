# Befehle in PowerShell ausführen

Öffne PowerShell im Ordner mit der Datei `WindowTabs.exe`. So listest du alle verfügbaren Befehle und ihre IDs auf:

```powershell
.\WindowTabs.exe --commands
```

Wenn WindowTabs läuft, kannst du einen Befehl über seine ID ausführen. Dieses Beispiel wechselt zum nächsten Tab:

```powershell
.\WindowTabs.exe --command next-tab
```

Der Befehl wirkt auf das Fenster im Vordergrund. Führst du ihn im Terminal aus, ist das das Terminalfenster. Verwende eine Verknüpfung oder ein Hotkey-Programm, um ihn auszulösen, während ein anderes Fenster aktiv ist.

## Einen Arbeitsbereich laden oder Apps gemeinsam starten

Ersetze `Project A` durch den Namen eines gespeicherten Arbeitsbereichs. Der zweite Aufruf startet beide Programme und gruppiert ihre Fenster. Beide Aufrufe starten WindowTabs bei Bedarf mit.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Zur Befehlsübersicht](./commands.md)
