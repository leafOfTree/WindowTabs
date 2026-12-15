# Esegui comandi da PowerShell

Apri PowerShell nella cartella di `WindowTabs.exe`. Per elencare i comandi disponibili e i relativi ID, esegui:

```powershell
.\WindowTabs.exe --commands
```

Con WindowTabs in esecuzione, puoi usare un ID per avviare un’azione. Questo esempio passa alla scheda successiva:

```powershell
.\WindowTabs.exe --command next-tab
```

Il comando agisce sulla finestra in primo piano. Se lo esegui dal terminale, quella finestra è il terminale stesso. Per usarlo mentre è attiva un’altra finestra, richiamalo con un collegamento o un programma per le scorciatoie da tastiera.

## Ripristina un’area o avvia più app insieme

Sostituisci `Project A` con il nome di un’area salvata. Il secondo esempio avvia entrambi i programmi e riunisce le loro finestre. Entrambe le opzioni avviano anche WindowTabs se necessario.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Elenco dei comandi](./commands.md)
