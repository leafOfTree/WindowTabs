---
description: Téléchargez WindowTabs, lancez-le pour la première fois et recherchez les mises à jour.
---

# Installer et mettre à jour WindowTabs

## Télécharger et lancer le programme {#install}

[Téléchargez la dernière version stable de WindowTabs.exe](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe), placez-le dans le dossier où vous souhaitez le conserver et double-cliquez dessus. Son icône apparaît dans la zone de notification. Si elle est masquée, affichez les icônes cachées.

<GuideDiagram kind="tray" caption="Parmi les icônes cachées, repérez celle qui représente deux onglets superposés." />

## Démarrer avec Windows {#startup}

Faites un clic droit sur l’icône et ouvrez **Paramètres… → Général**. Activez **Démarrer avec Windows** pour lancer WindowTabs à chaque ouverture de session.

## Installer une mise à jour {#update}

Cliquez sur le numéro de version au bas de la fenêtre des paramètres, puis sur **Vérifier maintenant**. Si le bouton **Télécharger et mettre à jour** s’affiche, cliquez dessus pour installer la mise à jour. WindowTabs redémarre ensuite. Vous pouvez aussi effectuer la mise à jour manuellement.

Téléchargez le nouvel exécutable. Faites un clic droit sur l’icône de notification et choisissez **Quitter WindowTabs**. Remplacez l’ancien fichier `WindowTabs.exe` et double-cliquez sur le nouveau. Vos réglages sont conservés.

## Désinstaller WindowTabs {#remove}

Désactivez **Démarrer avec Windows** si cette option est activée. Faites un clic droit sur l’icône de la zone de notification, choisissez **Quitter WindowTabs**, puis supprimez `WindowTabs.exe`.

Pour supprimer aussi vos paramètres, vérifiez l’emplacement du fichier sous **Paramètres → Assistance** avant de quitter l’application. Le chemin habituel est `%AppData%\WindowTabs\WindowTabsSettings.json`. En mode portable, le fichier se trouve à côté de l’exécutable. Supprimez le fichier de paramètres après avoir quitté l’application. Si le même dossier contient `WindowTabsSettings.json.bak` ou `WindowTabsSettings.txt`, déplacez ces fichiers ailleurs pour éviter que WindowTabs ne recharge les anciens paramètres au prochain démarrage.

## Pour aller plus loin {#next}

<div class="guide-next">
<a href="./"><strong>Créer son premier groupe d’onglets</strong><span>Réunissez le Bloc-notes et l’Explorateur dans une même barre.</span></a>
</div>
