---
description: Los problemen op met ontbrekende tabbladen, slepen en neerzetten, taakbalkknoppen, gebaren en sneltoetsen.
---

# Veelgestelde vragen

## Waarom heeft mijn venster geen tabbladbalk?

Beweeg de aanwijzer naar de gebruikelijke rand om te controleren of de balk [automatisch verborgen is](./appearance.md#troubleshooting). Verschijnt hij niet, kijk dan of [tabbladen voor deze app zijn ingeschakeld](./app-tabs.md). Probeer een gewoon venster. Dialoogvensters krijgen geen tabbladen.

## Waarom gebeurt er niets als ik iets loslaat?

Sleep een **WindowTabs-tabblad** naar de tabbladbalk van het andere venster om de vensters te groeperen. Sleep het tabblad voor een [gesplitste weergave](./split.md#drag) net binnen de rand van het andere venster. Houd het daar stil tot het voorbeeld groter wordt en laat dan los. Lukt het niet om een bestand neer te zetten, controleer dan de rechten van beide apps. Windows kan het slepen van bestanden uit een gewone app naar een app met beheerdersrechten blokkeren.

## Waarom heeft één groep meerdere taakbalkknoppen? {#taskbar-buttons}

Controleer of [taakbalkpictogrammen worden gegroepeerd](./taskbar.md). Is dat al zo, kijk dan of WindowTabs en de apps in de groep met dezelfde rechten worden uitgevoerd. Is alleen WindowTabs als administrator gestart, sluit het dan af en start het op de normale manier. [Melding op GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Hoe gebruik ik gebaren alleen in Verkenner? {#explorer-gestures}

Laat **Gebaren gebruiken** ingeschakeld. Schakel in de [instellingen voor gebaren](./gestures.md) **Overal** uit. Voeg je gebaren toe aan Verkenner (`explorer.exe`) en laat alleen deze app ingeschakeld. Wil je alleen in Photoshop kunnen slepen met de rechtermuisknop, laat **Overal** dan aan en schakel alleen de vermelding voor Photoshop uit. [Melding op GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Hoe houd ik Ctrl+cijfer beschikbaar voor mijn app? {#number-shortcuts}

Activeer een venster van de app en open het [opdrachtenpalet](./palette.md). Schakel **Tabbladen op nummer kiezen in deze app** uit. In andere apps kun je de cijfersneltoetsen blijven gebruiken. [Melding op GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Andere vragen

[Een sneltoets reageert niet](./shortcuts.md#troubleshooting) · [Er ontbreken vensters na het herstellen](./workspace.md#missing)

## Hoe meld ik een probleem?

Open **Instellingen → Ondersteuning**, vouw **Diagnostisch rapport** uit en kies **Rapport kopiëren als JSON**. Plak het rapport in een teksteditor en controleer de inhoud voordat je het deelt. Voeg de relevante delen toe aan je [melding op GitHub](https://github.com/leafOfTree/WindowTabs/issues). Beschrijf hoe je het probleem kunt reproduceren, wat je verwachtte en wat er gebeurde.
