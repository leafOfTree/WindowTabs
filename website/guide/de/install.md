---
description: Lade WindowTabs herunter, starte es zum ersten Mal und suche nach Updates.
---

# Installation und Updates

## Herunterladen und starten {#install}

[Lade die neueste stabile Version von WindowTabs.exe herunter](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe). Lege die Datei in dem Ordner ab, in dem du sie behalten möchtest, und starte sie mit einem Doppelklick. Im Infobereich der Taskleiste erscheint das WindowTabs-Symbol. Öffne bei Bedarf die ausgeblendeten Symbole.

<GuideDiagram kind="tray" caption="Das Symbol mit den zwei überlappenden Tabs gehört zu WindowTabs." />

## Mit Windows starten {#startup}

Klicke mit der rechten Maustaste auf das Symbol und öffne **Einstellungen… → Allgemein**. Aktiviere **Mit Windows starten**, damit WindowTabs bei der Anmeldung startet.

## Ein Update installieren {#update}

Klicke unten in den Einstellungen auf die Versionsnummer und wähle **Jetzt prüfen**. Wenn **Herunterladen und aktualisieren** angezeigt wird, kannst du das Update darüber installieren. WindowTabs startet anschließend neu. Du kannst das Programm auch manuell aktualisieren.

Lade die neue Programmdatei herunter. Wähle im Kontextmenü des Symbols **WindowTabs beenden**. Ersetze die alte `WindowTabs.exe` durch die neue und starte sie. Deine Einstellungen bleiben erhalten.

## WindowTabs entfernen {#remove}

Deaktiviere bei Bedarf **Mit Windows starten**. Klicke mit der rechten Maustaste auf das Symbol im Infobereich, wähle **WindowTabs beenden** und lösche dann `WindowTabs.exe`.

Wenn du auch deine Einstellungen entfernen möchtest, sieh vor dem Beenden unter **Einstellungen → Support** nach, wo die Einstellungsdatei liegt. Der übliche Pfad ist `%AppData%\WindowTabs\WindowTabsSettings.json`. Im portablen Modus liegt sie neben der Programmdatei. Lösche die Einstellungsdatei nach dem Beenden. Verschiebe auch `WindowTabsSettings.json.bak` und `WindowTabsSettings.txt` in einen anderen Ordner, falls sie vorhanden sind. Sonst kann WindowTabs beim nächsten Start die alten Einstellungen wieder laden.

## Nächste Schritte {#next}

<div class="guide-next">
<a href="./"><strong>Die erste Tabgruppe erstellen</strong><span>Gruppiere den Editor und den Explorer in einer gemeinsamen Tableiste.</span></a>
</div>
