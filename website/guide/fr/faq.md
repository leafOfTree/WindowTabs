---
description: Résolvez les problèmes d’onglets invisibles, de glisser-déposer, de barre des tâches, de gestes et de raccourcis.
---

# Questions fréquentes

## Pourquoi une fenêtre n’a-t-elle pas d’onglet ?

Placez le pointeur près du bord habituel pour vérifier le [masquage automatique](./appearance.md#troubleshooting). Si rien n’apparaît, vérifiez que [les onglets sont activés pour l’application](./app-tabs.md). Essayez une fenêtre ordinaire. Les boîtes de dialogue n’ont pas d’onglets.

## Pourquoi rien ne se passe quand je relâche la souris ?

Pour regrouper des fenêtres, faites glisser un **onglet WindowTabs** sur la barre d’onglets de l’autre fenêtre. Pour [fractionner la vue](./split.md#drag), placez l’onglet juste à l’intérieur du bord de l’autre fenêtre. Maintenez-le en place jusqu’à ce que l’aperçu s’agrandisse, puis relâchez le bouton. Si vous ne pouvez pas déposer un fichier, vérifiez les droits des deux applications. Windows peut bloquer le dépôt depuis une application aux droits ordinaires vers une autre exécutée en tant qu’administrateur.

## Pourquoi mon groupe a-t-il plusieurs boutons dans la barre des tâches ? {#taskbar-buttons}

Vérifiez le [regroupement des icônes](./taskbar.md), puis assurez-vous que les applications du groupe et WindowTabs s’exécutent avec les mêmes droits. Si seul WindowTabs est lancé en tant qu’administrateur, quittez-le et relancez-le normalement. [Signalement GitHub nº 84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Comment réserver les gestes à l’Explorateur ? {#explorer-gestures}

Laissez l’option **Utiliser les gestes** activée. Dans les [réglages des gestes](./gestures.md), désactivez **Partout**, ajoutez vos gestes à l’Explorateur (`explorer.exe`) et laissez uniquement cette application activée. Si vous souhaitez simplement conserver le glisser-déposer avec le bouton droit dans Photoshop, laissez **Partout** activé et désactivez l’entrée Photoshop. [Signalement GitHub nº 125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Comment conserver les raccourcis Ctrl+chiffre de mon application ? {#number-shortcuts}

Activez une fenêtre de l’application concernée et ouvrez la [palette de commandes](./palette.md). Désactivez **Changer d’onglet par numéro dans cette application**. Les raccourcis restent disponibles dans les autres applications. [Signalement GitHub nº 5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Autres questions

[Un raccourci ne répond pas](./shortcuts.md#troubleshooting) · [Des fenêtres manquent après la restauration](./workspace.md#missing)

## Signaler un problème

Ouvrez **Paramètres → Assistance**, développez **Rapport de diagnostic** et sélectionnez **Copier le rapport en JSON**. Collez le rapport dans un éditeur de texte et relisez-le avant de le partager. Dans votre [signalement sur GitHub](https://github.com/leafOfTree/WindowTabs/issues), joignez les éléments utiles du rapport et indiquez les étapes pour reproduire le problème, le résultat attendu et le résultat obtenu.
