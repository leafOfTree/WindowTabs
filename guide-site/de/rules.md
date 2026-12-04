# Fenster verschiedener Apps per Regel gruppieren

1. Öffne **Einstellungen → Anwendungsregeln → App-übergreifende Gruppen**. Erstelle eine Gruppe und füge die Apps hinzu, die du für dieselbe Aufgabe brauchst.
2. Sollen nur bestimmte Fenster dazugehören, klicke in der Gruppenzeile auf die App. Lege eine Bedingung für den Fenstertitel, die Fensterklasse oder die Befehlszeile fest.
3. Öffne ein passendes Fenster und prüfe, ob sein Tab in der Gruppe erscheint. Probiere bei einer Titelbedingung auch ein Fenster mit anderem Titel aus. Es sollte separat bleiben.

<RuleSettings mode="cross" page="Anwendungsregeln" :labels='["App-übergreifende Gruppen", "Gruppe hinzufügen", "Fenstertitel", "Fensterklasse", "Befehlszeile"]' caption="Wähle Gruppe hinzufügen. Über + in der Gruppenzeile fügst du Apps hinzu. Klicke auf eine App, um die Bedingungen für ihre Fenster festzulegen." />

<GuideDiagram kind="rule" caption="Die Titelbedingung Atlas erfasst beide Atlas-Fenster. Notes bleibt außerhalb der Gruppe." />

## Ein Fenster landet in der falschen Gruppe {#troubleshooting}

- Bei Fenstern derselben App prüfe **Fenster automatisch gruppieren** im Kontextmenü eines Tabs.
- Bei verschiedenen Apps prüfe unter **Einstellungen → Anwendungsregeln** die App-übergreifenden Gruppen und darunter die gemerkten manuellen Gruppen.
- Öffne nach einer Änderung ein neues Fenster, um die Regel zu testen. Bereits gruppierte Fenster kannst du durch Herausziehen ihres Tabs lösen.

## Nächste Schritte {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Arbeitsbereiche speichern und wiederherstellen</strong><span>Hole deine Gruppen an ihre gespeicherten Positionen zurück.</span></a>
<a href="./edit.html"><strong>Gruppen bearbeiten</strong><span>Verteile Fenster auf Gruppen und speichere die neue Anordnung.</span></a>
</div>
