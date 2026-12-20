---
description: Finde Hilfe zu fehlenden Tabs, Problemen beim Ziehen und Ablegen, Taskleistensymbolen, Gesten und Tastenkürzeln.
---

# Häufige Fragen

## Warum fehlt die Tableiste?

Bewege den Mauszeiger an den üblichen Rand, um eine [automatisch ausgeblendete Leiste](./appearance.md#troubleshooting) anzuzeigen. Bleibt sie unsichtbar, prüfe, ob [Tabs für die App aktiviert](./app-tabs.md) sind. Teste ein normales Fenster. Dialogfenster erhalten keine Tabs.

## Warum passiert beim Ablegen nichts?

Um Fenster zu gruppieren, ziehe einen **WindowTabs-Tab** auf die Tableiste des anderen Fensters. Für die [geteilte Ansicht](./split.md#drag) ziehst du ihn knapp innerhalb des anderen Fensters an den Rand. Halte ihn dort, bis sich die Vorschau vergrößert, und lass dann los. Lässt sich eine Datei nicht ablegen, prüfe die Berechtigungen beider Apps. Windows kann das Ablegen aus einer normalen App in einer mit Administratorrechten gestarteten App blockieren.

## Warum hat eine Gruppe mehrere Taskleistensymbole? {#taskbar-buttons}

Prüfe, ob das [Zusammenfassen der Symbole](./taskbar.md) eingeschaltet ist. Falls ja, sollten WindowTabs und die gruppierten Apps mit denselben Berechtigungen laufen. Wird nur WindowTabs als Administrator ausgeführt, beende es und starte es normal. [GitHub-Meldung Nr. 84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Wie verwende ich Gesten nur im Explorer? {#explorer-gestures}

Lass **Gesten verwenden** eingeschaltet. Deaktiviere in den [Gesteneinstellungen](./gestures.md) die Option **Überall**. Weise dem Explorer (`explorer.exe`) deine Gesten zu und lass nur diese App aktiviert. Brauchst du das Ziehen mit der rechten Maustaste nur in Photoshop, lass **Überall** eingeschaltet und deaktiviere stattdessen den Photoshop-Eintrag. [GitHub-Meldung Nr. 125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Wie behalte ich Strg+Ziffer für meine App? {#number-shortcuts}

Aktiviere ein Fenster der App. Öffne die [Befehlspalette](./palette.md) und schalte **In dieser App Tabs per Nummer wechseln** aus. In anderen Apps kannst du weiterhin per Zifferntaste den Tab wechseln. [GitHub-Meldung Nr. 5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Weitere Fragen

[Ein Tastenkürzel reagiert nicht](./shortcuts.md#troubleshooting) · [Nach dem Wiederherstellen fehlen Fenster](./workspace.md#missing)

## Ein Problem melden

Öffne **Einstellungen → Support**, klappe **Diagnosebericht** auf und wähle **Bericht als JSON kopieren**. Füge den Bericht in einen Texteditor ein und prüfe den Inhalt, bevor du ihn weitergibst. Füge deiner [Meldung auf GitHub](https://github.com/leafOfTree/WindowTabs/issues) die relevanten Angaben bei. Beschreibe, wie sich der Fehler nachstellen lässt, was du erwartet hast und was tatsächlich passiert ist.
