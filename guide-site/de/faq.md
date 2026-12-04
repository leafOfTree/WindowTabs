# Häufige Fragen

## Warum fehlt die Tableiste?

Bewege den Mauszeiger an den üblichen Rand, um eine [automatisch ausgeblendete Leiste](./appearance.md#troubleshooting) anzuzeigen. Bleibt sie unsichtbar, prüfe, ob [Tabs für die App aktiviert](./app-tabs.md) sind. Teste ein normales Fenster. Dialogfenster erhalten keine Tabs.

## Warum passiert beim Ablegen nichts?

Ziehe zum Gruppieren **den WindowTabs-Tab über dem Fenster** auf die Tableiste des Zielfensters. Für die [geteilte Ansicht](./split.md#drag) halte den Tab knapp innerhalb des Fensterrands und lass erst los, wenn sich die Vorschau vergrößert hat. Ziehst du eine Datei, prüfe die Berechtigungen. Windows verhindert das Ablegen aus einer normal gestarteten App in einer als Administrator gestarteten App.

## Warum hat eine Gruppe mehrere Taskleistensymbole? {#taskbar-buttons}

Prüfe, ob das [Zusammenfassen der Symbole](./taskbar.md) eingeschaltet ist. Falls ja, sollten WindowTabs und die gruppierten Apps mit denselben Berechtigungen laufen. Wird nur WindowTabs als Administrator ausgeführt, beende es und starte es normal. [GitHub-Meldung Nr. 84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Wie verwende ich Gesten nur im Explorer? {#explorer-gestures}

Deaktiviere in den [Gesteneinstellungen](./gestures.md) die Option **Überall**. Weise dem Explorer (`explorer.exe`) deine Gesten zu und lass nur diese App aktiviert. Brauchst du das Ziehen mit der rechten Maustaste nur in Photoshop, lass **Überall** eingeschaltet und deaktiviere stattdessen den Photoshop-Eintrag. [GitHub-Meldung Nr. 125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Wie behalte ich Strg+Ziffer für meine App? {#number-shortcuts}

Aktiviere ein Fenster der App. Öffne die [Befehlspalette](./palette.md) und schalte **In dieser App Tabs per Nummer wechseln** aus. In anderen Apps kannst du die Nummernkürzel weiterhin verwenden. [GitHub-Meldung Nr. 5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Weitere Fragen

[Ein Tastenkürzel reagiert nicht](./shortcuts.md#troubleshooting) · [Nach dem Wiederherstellen fehlen Fenster](./workspace.md)

## Ein Problem melden

Öffne **Einstellungen → Support**. Wähle unter **Problembehandlungsbericht** die Option **Bericht als JSON kopieren**. Füge den Bericht einer [Meldung auf GitHub](https://github.com/leafOfTree/WindowTabs/issues) bei. Beschreibe deine Schritte, welches Ergebnis du erwartet hast und was tatsächlich passiert ist.
