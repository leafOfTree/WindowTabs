---
description: Elenca i comandi, eseguili tramite ID o ripristina un’area di lavoro da PowerShell.
---

# Esegui comandi da PowerShell

Apri PowerShell nella cartella che contiene `WindowTabs.exe`. Il comando seguente elenca i comandi disponibili e i relativi ID.

```powershell
.\WindowTabs.exe --commands
```

Specifica dopo `--command` l’ID del comando da eseguire. Questo esempio passa alla scheda successiva del gruppo attivo.

```powershell
.\WindowTabs.exe --command next-tab
```

I comandi che controllano le finestre agiscono sulla finestra in primo piano. Se esegui l’esempio dal terminale, il comando si applica al terminale stesso. Per cambiare scheda in un’altra finestra, tienila in primo piano ed esegui il comando tramite un collegamento o un gestore di scorciatoie da tastiera.

## Ripristina un’area di lavoro o avvia più app insieme

Usa `--workspaces` per elencare i nomi delle aree di lavoro salvate. Nel primo esempio sostituisci `Project A` con il nome dell’area da ripristinare. Il secondo esempio avvia Blocco note ed Esplora file e raggruppa le loro finestre. Esegui l’esempio che ti serve. Entrambi avviano anche WindowTabs se necessario.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Elenco dei comandi](./commands.md)
