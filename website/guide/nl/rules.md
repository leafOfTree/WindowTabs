---
description: Groepeer vensters van verschillende apps automatisch met een regel.
---

# Vensters van verschillende apps groeperen met een regel

1. Open **Instellingen → Appregels → Groepen met meerdere apps** en klik op **Groep toevoegen**. Voeg apps toe met de knop **+** in de rij van de groep.
2. Bij elke app die je toevoegt, is eerst **Alle vensters** geselecteerd. Klik in de groep op de naam van de app om te bepalen welke vensters erbij horen. Wijzigingen gelden meteen en kunnen ook geopende vensters verplaatsen. Handmatig gemaakte groepen blijven intact.

<GuideScreenshot kind="cross" caption="In de Engelse interface opent een klik op notepad.exe de lijst met voorwaarden. Hier is All windows (Alle vensters) geselecteerd." />

Wil je bijvoorbeeld de vensters van één project groeperen, kies dan **Venstertitel…**, selecteer **Bevat** en typ `Atlas`. Stel de voorwaarde in voor elke app die je wilt filteren. Vul per regel één waarde in. Eén overeenkomst is genoeg. Er wordt geen onderscheid gemaakt tussen hoofdletters en kleine letters.

<GuideDiagram kind="rule" caption="Met Atlas als titelvoorwaarde komen beide Atlas-vensters in de groep. Notes blijft erbuiten." />

**Tabbladtitel…** gebruikt de titel op het tabblad, ook als je die zelf hebt gekozen. **Vensterklasse…** is handig als de venstertitel vaak verandert. **Opdrachtregel…** controleert alleen de opstartargumenten en slaat het pad naar het programma over.

WindowTabs gebruikt de eerste voorwaarde waaraan het venster van de app voldoet. Voldoet het aan geen enkele voorwaarde, dan controleert WindowTabs eerst de regel **Alle vensters** en daarna [automatisch groeperen](./auto-group.md).

## Een venster zit in de verkeerde groep {#troubleshooting}

- Zijn de vensters van dezelfde app, controleer dan **Vensters automatisch groeperen** in het menu van een tabblad.
- Gaat het om verschillende apps, controleer dan de regels onder **Groepen met meerdere apps** en de lijst **Handmatig gemaakte groepen** eronder. Met **Groepering opheffen** verwijder je een opgeslagen handmatige groep en maak je de vensters los zonder ze te sluiten.
- Open na een wijziging een nieuw venster om de regel te testen. Een venster dat al in een groep zit maak je los door zijn tabblad uit de balk te slepen.

## Volgende stappen {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Een werkruimte opslaan en herstellen</strong><span>Zet groepen en vensters terug op hun opgeslagen plek.</span></a>
<a href="./edit.html"><strong>Groepen bewerken</strong><span>Verplaats vensters tussen groepen en sla de indeling op.</span></a>
</div>
