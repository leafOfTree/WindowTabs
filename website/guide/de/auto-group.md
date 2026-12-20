---
description: Gruppiere neue Explorer-Fenster automatisch und erfahre, wann Regeln für mehrere Apps Vorrang haben.
---

# Fenster einer App automatisch gruppieren

1. Öffne den Datei-Explorer. Setze unter **Einstellungen → Anwendungsregeln** in der Zeile `explorer.exe` ein Häkchen bei **Automatische Gruppierung**. Damit aktivierst du auch **Tabs**. Mit **Tabs** allein bleiben die Fenster getrennt, sofern keine Regel sie zusammenfasst.
2. Öffne ein zweites Explorer-Fenster auf demselben virtuellen Desktop. Ein neuer Tab im Explorer löst keine Gruppierung aus. Du kannst die Funktion auch per Rechtsklick auf einen WindowTabs-Tab unter **Fenster automatisch gruppieren** ein- und ausschalten.

<GuideScreenshot kind="auto" caption="In der englischen Oberfläche sind beim Explorer Tabs und Auto-group (Automatische Gruppierung) aktiviert, beim Editor nur Tabs." />

<ProductDemo kind="auto-group" label="Die Explorer-Fenster bilden eine Gruppe. Der animierte Übergang wurde zur Veranschaulichung ins Video eingefügt." />

## In welche Gruppe kommt ein Fenster? {#priority}

1. Nach einem Neustart versucht WindowTabs zuerst, die noch offenen Fenster wieder ihren bisherigen Gruppen zuzuordnen. Für neue Fenster hat eine passende [Regel für mehrere Apps](./rules.md) Vorrang vor der automatischen Gruppierung.
2. Ist **Automatische Gruppierung** aktiviert, kommen die übrigen neuen Fenster in die automatische Gruppe der App auf demselben virtuellen Desktop. Gibt es noch keine, beginnt mit dem ersten Fenster eine neue Gruppe. Von Hand erstellte Gruppen bleiben getrennt.
3. Gilt eine aktive Regel für **Alle Fenster**, ist die Zeile der App ausgegraut. Deine Auswahl bleibt erhalten. Um sie zu ändern, grenze die Regel etwa über den Fenstertitel ein oder deaktiviere sie.

## Nächste Schritte {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Fenster verschiedener Apps per Regel gruppieren</strong><span>Fasse Fenster verschiedener Apps automatisch in einer Gruppe zusammen.</span></a>
<a href="./edit.html"><strong>Gruppen bearbeiten</strong><span>Verteile Fenster auf Gruppen und speichere die neue Anordnung.</span></a>
</div>
