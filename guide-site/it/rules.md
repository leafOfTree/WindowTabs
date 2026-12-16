---
description: Crea una regola per riunire le finestre di app diverse nello stesso gruppo.
---

# Raggruppa le finestre di app diverse con una regola

1. Apri **Impostazioni → Regole delle app → Gruppi con più app** e fai clic su **Aggiungi gruppo**. Aggiungi le app con il pulsante **+** nella riga del gruppo.
2. Per ogni app aggiunta è selezionata l’opzione **Tutte le finestre**. Fai clic sul nome dell’app nel gruppo per limitare le finestre da includere. Le modifiche hanno effetto immediato e possono spostare le finestre già aperte. I gruppi creati a mano restano invariati.

<GuideScreenshot kind="cross" caption="Nell’interfaccia in inglese, un clic su notepad.exe apre il menu delle condizioni. È selezionata l’opzione All windows (Tutte le finestre)." />

Per raggruppare le finestre di un progetto, ad esempio, scegli **Titolo della finestra…**, seleziona **Contiene** e digita `Atlas`. Imposta la condizione per ogni app da filtrare. Inserisci un valore per riga. Basta che corrisponda una delle righe, senza distinzione tra maiuscole e minuscole.

<GuideDiagram kind="rule" caption="La condizione sul titolo Atlas riunisce entrambe le finestre Atlas. Notes rimane fuori dal gruppo." />

**Titolo della scheda…** usa il titolo visualizzato sulla scheda, anche se l’hai modificato. **Classe della finestra…** è utile se il titolo della finestra cambia spesso. **Riga di comando…** verifica solo gli argomenti di avvio ed esclude il percorso del programma.

WindowTabs applica la prima condizione che corrisponde alla finestra dell’app. Se nessuna condizione corrisponde, verifica prima la regola **Tutte le finestre** e poi il [raggruppamento automatico](./auto-group.md).

## Una finestra è entrata nel gruppo sbagliato {#troubleshooting}

- Se le finestre appartengono alla stessa app, controlla **Raggruppa automaticamente le finestre** nel menu di una scheda.
- Per finestre di app diverse, controlla le regole in **Gruppi con più app** e l’elenco **Gruppi creati manualmente** subito sotto. Scegli **Separa il gruppo** per eliminare un gruppo manuale salvato e separare le finestre senza chiuderle.
- Dopo aver cambiato una regola, apri un’altra finestra per provarla. Per separare una finestra già raggruppata, trascina la scheda fuori dalla barra.

## Passaggi successivi {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Salva e ripristina un’area di lavoro</strong><span>Ritrova i gruppi e le posizioni delle finestre.</span></a>
<a href="./edit.html"><strong>Modifica i gruppi</strong><span>Sposta le finestre tra i gruppi e salva la disposizione.</span></a>
</div>
