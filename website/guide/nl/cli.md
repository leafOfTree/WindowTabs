---
description: Bekijk de lijst met opdrachten, voer een opdracht uit met de ID of herstel een werkruimte vanuit PowerShell.
---

# Opdrachten uitvoeren in PowerShell

Open PowerShell in de map met `WindowTabs.exe`. Met de volgende opdracht krijg je een lijst van de beschikbare opdrachten en hun ID’s.

```powershell
.\WindowTabs.exe --commands
```

Geef na `--command` de ID op van de opdracht die je wilt uitvoeren. Dit voorbeeld schakelt over naar het volgende tabblad van de actieve groep.

```powershell
.\WindowTabs.exe --command next-tab
```

Vensteropdrachten gelden voor het venster op de voorgrond. Als je dit voorbeeld in een terminal uitvoert, is dat de terminal zelf. Wil je in een ander venster van tabblad wisselen? Houd dat venster dan op de voorgrond en voer de opdracht uit via een snelkoppeling of een sneltoetsprogramma.

## Een werkruimte herstellen of meerdere apps tegelijk starten

Met `--workspaces` zie je de namen van je opgeslagen werkruimten. Vervang in het eerste voorbeeld `Project A` door de naam van de werkruimte die je wilt herstellen. Het tweede voorbeeld start Kladblok en Verkenner en groepeert hun vensters. Voer het voorbeeld uit dat je nodig hebt. Beide starten zo nodig ook WindowTabs.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Opdrachtenoverzicht](./commands.md)
