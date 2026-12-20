---
description: Risolvi i problemi relativi alle schede, al trascinamento, alla barra delle applicazioni, ai gesti e alle scorciatoie.
---

# Domande frequenti

## Perché una finestra non ha la barra delle schede?

Porta il puntatore sul bordo abituale per verificare se la barra [è nascosta](./appearance.md#troubleshooting). Se non appare, controlla che [le schede siano attive per l’app](./app-tabs.md). Prova con una finestra normale. Le finestre di dialogo non hanno schede.

## Perché non succede nulla quando rilascio il mouse?

Per raggruppare due finestre, trascina una **scheda di WindowTabs** sulla barra delle schede dell’altra finestra. Per [dividere la vista](./split.md#drag), trascina la scheda appena all’interno del bordo dell’altra finestra. Tienila ferma finché l’anteprima si espande, poi rilascia il pulsante. Se non riesci a rilasciare un file, verifica i permessi delle due app. Windows può impedire il trascinamento da un’app con permessi normali a una avviata come amministratore.

## Perché un gruppo ha più pulsanti sulla barra delle applicazioni? {#taskbar-buttons}

Verifica che il [raggruppamento delle icone](./taskbar.md) sia attivo. Se lo è, controlla che WindowTabs e le app del gruppo vengano eseguiti con gli stessi permessi. Se solo WindowTabs è avviato come amministratore, chiudilo e riaprilo normalmente. [Segnalazione GitHub n. 84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Come uso i gesti solo in Esplora file? {#explorer-gestures}

Lascia attiva l’opzione **Usa i gesti**. Nelle [impostazioni dei gesti](./gestures.md), disattiva **Ovunque**. Aggiungi i tuoi gesti a Esplora file (`explorer.exe`) e lascia attiva solo questa app. Se invece ti serve trascinare con il tasto destro solo in Photoshop, lascia attivo **Ovunque** e disattiva la voce di Photoshop. [Segnalazione GitHub n. 125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Come mantengo le scorciatoie Ctrl+numero per la mia app? {#number-shortcuts}

Attiva la finestra dell’app e apri la [tavolozza dei comandi](./palette.md). Disattiva **Passa alle schede per numero in questa app**. Le scorciatoie numeriche restano disponibili nelle altre app. [Segnalazione GitHub n. 5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Altri dubbi

[Una scorciatoia non risponde](./shortcuts.md#troubleshooting) · [Mancano finestre dopo il ripristino](./workspace.md#missing)

## Come segnalo un problema?

Apri **Impostazioni → Assistenza**, espandi **Rapporto di diagnostica** e scegli **Copia il rapporto come JSON**. Incolla il rapporto in un editor di testo e controllane il contenuto prima di condividerlo. Nella [segnalazione su GitHub](https://github.com/leafOfTree/WindowTabs/issues), includi le parti pertinenti del rapporto e descrivi i passaggi per riprodurre il problema, il risultato previsto e quello effettivo.
