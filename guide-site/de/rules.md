---
description: Fasse Fenster verschiedener Apps automatisch in einer Gruppe zusammen.
---

# Fenster verschiedener Apps per Regel gruppieren

1. Öffne **Einstellungen → Anwendungsregeln → App-übergreifende Gruppen** und klicke auf **Gruppe hinzufügen**. Mit der Schaltfläche **+** in der Gruppenzeile fügst du Apps hinzu.
2. Für jede neue App ist zunächst **Alle Fenster** ausgewählt. Klicke in der Gruppe auf den Namen der App, um die Auswahl einzugrenzen. Änderungen gelten sofort und können bereits geöffnete Fenster verschieben. Von Hand erstellte Gruppen bleiben erhalten.

<GuideScreenshot kind="cross" caption="Ein Klick auf notepad.exe öffnet die Liste der Bedingungen. In der englischen Oberfläche ist hier All windows (Alle Fenster) ausgewählt." />

Um zum Beispiel die Fenster eines Projekts zu gruppieren, wähle **Fenstertitel…** und dann **Enthält**. Gib `Atlas` ein. Lege die Bedingung für jede App fest, deren Fenster du filtern willst. Gib pro Zeile einen Wert ein. Groß- und Kleinschreibung spielen keine Rolle. Ein Treffer in einer Zeile genügt.

<GuideDiagram kind="rule" caption="Die Titelbedingung Atlas erfasst beide Atlas-Fenster. Notes bleibt außerhalb der Gruppe." />

**Tabtitel…** prüft den angezeigten Tabtitel, auch wenn du ihn geändert hast. **Fensterklasse…** eignet sich für oft wechselnde Fenstertitel. **Befehlszeile…** prüft nur die Startargumente und lässt den Programmpfad aus.

WindowTabs verwendet die erste passende Bedingung für die App. Trifft keine zu, prüft es zunächst die Regel **Alle Fenster** und dann die [automatische Gruppierung](./auto-group.md).

## Ein Fenster landet in der falschen Gruppe {#troubleshooting}

- Bei Fenstern derselben App prüfe **Fenster automatisch gruppieren** im Kontextmenü eines Tabs.
- Prüfe bei verschiedenen Apps die Regeln unter **App-übergreifende Gruppen** und darunter die Liste **Manuell erstellte Gruppen**. Mit **Gruppierung aufheben** löschst du die gespeicherte manuelle Gruppe und trennst ihre Fenster, ohne sie zu schließen.
- Öffne nach einer Änderung ein neues Fenster, um die Regel zu testen. Bereits gruppierte Fenster kannst du durch Herausziehen ihres Tabs lösen.

## Nächste Schritte {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Arbeitsbereiche speichern und wiederherstellen</strong><span>Stelle die gespeicherten Gruppen und Fensterpositionen wieder her.</span></a>
<a href="./edit.html"><strong>Gruppen bearbeiten</strong><span>Verteile Fenster auf Gruppen und speichere die neue Anordnung.</span></a>
</div>
