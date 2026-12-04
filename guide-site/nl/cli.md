# Opdrachten uitvoeren in PowerShell

Open PowerShell in de map met `WindowTabs.exe`. Met deze opdracht zie je de beschikbare opdrachten en hun ID’s:

```powershell
.\WindowTabs.exe --commands
```

Als WindowTabs actief is, kun je met een ID een actie uitvoeren. Dit voorbeeld gaat naar het volgende tabblad:

```powershell
.\WindowTabs.exe --command next-tab
```

De actie geldt voor het venster op de voorgrond. Voer je de opdracht in de terminal uit, dan is dat de terminal zelf. Gebruik een snelkoppeling of een sneltoetsprogramma om de opdracht uit te voeren terwijl een ander venster actief is.

## Een werkruimte herstellen of apps samen starten

Vervang `Project A` door de naam van een opgeslagen werkruimte. Het tweede voorbeeld start beide programma’s en groepeert hun vensters. Beide opties starten WindowTabs als het nog niet actief is.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Opdrachtenoverzicht](./commands.md)
