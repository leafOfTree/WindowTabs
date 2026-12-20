---
description: Raggruppa automaticamente le nuove finestre di Esplora file e scopri quando hanno la precedenza le regole per più app.
---

# Raggruppa automaticamente le finestre di un’app

1. Apri Esplora file. In **Impostazioni → Regole delle app**, seleziona **Raggruppamento automatico** nella riga `explorer.exe`. In questo modo si attiva anche **Schede**. Con la sola opzione **Schede** le finestre restano separate, a meno che non ci sia una regola che le raggruppa.
2. Apri una seconda finestra di Esplora file sullo stesso desktop virtuale. Aprire una scheda in Esplora file non avvia il raggruppamento. Puoi anche fare clic con il tasto destro su una scheda di WindowTabs e selezionare o deselezionare **Raggruppa automaticamente le finestre**.

<GuideScreenshot kind="auto" caption="Nell’interfaccia in inglese, per Esplora file sono selezionate le opzioni Tabs (Schede) e Auto-group (Raggruppamento automatico). Per Blocco note è selezionata solo Tabs." />

<ProductDemo kind="auto-group" label="Le finestre di Esplora file formano un gruppo. La transizione animata è stata aggiunta al video per illustrare il raggruppamento." />

## In quale gruppo entra la finestra? {#priority}

1. Al riavvio, WindowTabs prova prima a riportare le finestre ancora aperte nei gruppi precedenti. Per le nuove finestre, le [regole per più app](./rules.md) applicabili hanno la precedenza sul raggruppamento automatico.
2. Con **Raggruppamento automatico** attivo, le altre finestre nuove entrano nel gruppo automatico dell’app sullo stesso desktop virtuale. Se il gruppo non esiste, ne viene creato uno con la prima finestra. I gruppi creati a mano restano separati.
3. Se è attiva una regola per **Tutte le finestre**, la riga dell’app è disabilitata e le tue scelte vengono conservate. Per modificarle, limita la regola con una condizione, ad esempio il titolo della finestra, oppure disattivala.

## Passaggi successivi {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Raggruppa le finestre di app diverse con una regola</strong><span>Crea una regola per riunire le finestre di app diverse nello stesso gruppo.</span></a>
<a href="./edit.html"><strong>Modifica i gruppi</strong><span>Sposta le finestre tra i gruppi e salva la disposizione.</span></a>
</div>
