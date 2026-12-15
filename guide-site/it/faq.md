# Domande frequenti

## Perché una finestra non ha la barra delle schede?

Porta il puntatore sul bordo abituale per verificare se la barra [è nascosta](./appearance.md#troubleshooting). Se non appare, controlla che [le schede siano attive per l’app](./app-tabs.md). Prova con una finestra normale. Le finestre di dialogo non hanno schede.

## Perché non succede nulla quando rilascio il mouse?

Per raggruppare due finestre, trascina **la scheda di WindowTabs sopra la finestra** sulla barra delle schede dell’altra finestra. Per [dividere la vista](./split.md#drag), mantieni la scheda appena all’interno del bordo e rilasciala quando l’anteprima si è estesa. Se stai trascinando un file, verifica i permessi: Windows impedisce di trascinare file da un’app con permessi normali a una avviata come amministratore.

## Perché un gruppo ha più pulsanti sulla barra delle applicazioni? {#taskbar-buttons}

Verifica che il [raggruppamento delle icone](./taskbar.md) sia attivo. Se lo è, controlla che WindowTabs e le app del gruppo vengano eseguiti con gli stessi permessi. Se solo WindowTabs è avviato come amministratore, chiudilo e riaprilo normalmente. [Segnalazione GitHub n. 84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Come uso i gesti solo in Esplora file? {#explorer-gestures}

Nelle [impostazioni dei gesti](./gestures.md), disattiva **Ovunque**. Aggiungi i tuoi gesti a Esplora file (`explorer.exe`) e lascia attiva solo questa app. Se invece ti serve trascinare con il tasto destro solo in Photoshop, lascia attivo **Ovunque** e disattiva la voce di Photoshop. [Segnalazione GitHub n. 125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Come mantengo le scorciatoie Ctrl+numero per la mia app? {#number-shortcuts}

Attiva la finestra dell’app e apri la [tavolozza dei comandi](./palette.md). Disattiva **Passa alle schede per numero in questa app**. Le scorciatoie numeriche restano disponibili nelle altre app. [Segnalazione GitHub n. 5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Altri dubbi

[Una scorciatoia non risponde](./shortcuts.md#troubleshooting) · [Mancano finestre dopo il ripristino](./workspace.md)

## Come segnalo un problema?

Apri **Impostazioni → Assistenza**. In **Rapporto di risoluzione dei problemi** scegli **Copia il rapporto come JSON**. Allegalo a una [segnalazione su GitHub](https://github.com/leafOfTree/WindowTabs/issues) e descrivi i passaggi seguiti, il risultato atteso e quello ottenuto.
