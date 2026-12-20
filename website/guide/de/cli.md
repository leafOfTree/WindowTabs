---
description: Liste in PowerShell Befehle auf, führe sie per ID aus oder stelle einen Arbeitsbereich wieder her.
---

# Befehle in PowerShell ausführen

Öffne PowerShell im Ordner mit der Datei `WindowTabs.exe`. Der folgende Aufruf listet alle verfügbaren Befehle und ihre IDs auf.

```powershell
.\WindowTabs.exe --commands
```

Gib nach `--command` die ID des Befehls an, den du ausführen möchtest. Dieses Beispiel wechselt in der aktiven Gruppe zum nächsten Tab.

```powershell
.\WindowTabs.exe --command next-tab
```

Fensterbefehle wirken auf das Fenster im Vordergrund. Führst du das Beispiel im Terminal aus, betrifft der Befehl das Terminalfenster selbst. Um den Tab in einem anderen Fenster zu wechseln, lass dieses Fenster im Vordergrund und löse den Befehl über eine Verknüpfung oder ein Hotkey-Programm aus.

## Einen Arbeitsbereich wiederherstellen oder mehrere Apps gemeinsam starten

Mit `--workspaces` listest du die Namen der gespeicherten Arbeitsbereiche auf. Ersetze im ersten Beispiel `Project A` durch den Namen des Arbeitsbereichs, den du wiederherstellen möchtest. Das zweite Beispiel startet den Windows-Editor und den Datei-Explorer und gruppiert ihre Fenster. Führe den passenden Befehl aus. Beide starten bei Bedarf auch WindowTabs.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Befehlsübersicht](./commands.md)
