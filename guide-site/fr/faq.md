# Questions fréquentes

## Pourquoi une fenêtre n’a-t-elle pas d’onglet ?

Placez le pointeur près du bord habituel pour vérifier le [masquage automatique](./appearance.md#troubleshooting). Si rien n’apparaît, vérifiez que [les onglets sont activés pour l’application](./app-tabs.md). Essayez une fenêtre ordinaire. Les boîtes de dialogue n’ont pas d’onglets.

## Pourquoi rien ne se passe quand je relâche la souris ?

Pour réunir deux fenêtres, faites glisser **l’onglet WindowTabs au-dessus de la fenêtre** sur la barre d’onglets de l’autre fenêtre. Pour [fractionner la vue](./split.md#drag), maintenez l’onglet juste à l’intérieur du bord jusqu’à ce que l’aperçu s’agrandisse, puis relâchez. Si vous déposez un fichier, vérifiez les droits des applications : Windows bloque le dépôt depuis une application ordinaire vers une application lancée en tant qu’administrateur.

## Pourquoi mon groupe a-t-il plusieurs boutons dans la barre des tâches ? {#taskbar-buttons}

Vérifiez le [regroupement des icônes](./taskbar.md), puis les droits des applications du groupe et de WindowTabs. Si seul WindowTabs est lancé en tant qu’administrateur, quittez-le et relancez-le normalement. [Signalement GitHub nº 84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Comment réserver les gestes à l’Explorateur ? {#explorer-gestures}

Dans les [réglages des gestes](./gestures.md), désactivez **Partout**, ajoutez vos gestes à l’Explorateur (`explorer.exe`) et laissez uniquement cette application activée. Si vous souhaitez simplement conserver le glisser-déposer avec le bouton droit dans Photoshop, laissez **Partout** activé et désactivez l’entrée Photoshop. [Signalement GitHub nº 125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Comment conserver les raccourcis Ctrl+chiffre de mon application ? {#number-shortcuts}

Activez une fenêtre de l’application concernée et ouvrez la [palette de commandes](./palette.md). Désactivez **Changer d’onglet par numéro dans cette application**. Les raccourcis restent disponibles dans les autres applications. [Signalement GitHub nº 5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Autres questions

[Un raccourci ne répond pas](./shortcuts.md#troubleshooting) · [Des fenêtres manquent après la restauration](./workspace.md)

## Signaler un problème

Ouvrez **Paramètres → Assistance**. Sous **Rapport de résolution des problèmes**, choisissez **Copier le rapport en JSON**. Joignez-le à un [signalement sur GitHub](https://github.com/leafOfTree/WindowTabs/issues) en précisant les étapes suivies, le résultat attendu et ce qui s’est passé.
