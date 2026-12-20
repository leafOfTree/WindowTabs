---
description: Regroupez automatiquement les fenêtres de plusieurs applications.
---

# Regrouper les fenêtres de plusieurs applications avec une règle

1. Ouvrez **Paramètres → Règles des applications → Groupes multi-applications** et cliquez sur **Ajouter un groupe**. Utilisez le bouton **+** sur la ligne du groupe pour ajouter des applications.
2. Pour chaque application ajoutée, l’option **Toutes les fenêtres** est sélectionnée par défaut. Cliquez sur le nom de l’application dans le groupe pour limiter les fenêtres à inclure. Les modifications s’appliquent immédiatement et peuvent déplacer des fenêtres déjà ouvertes. Les groupes créés manuellement restent intacts.

<GuideScreenshot kind="cross" caption="Dans l’interface en anglais, un clic sur notepad.exe ouvre la liste des conditions. L’option All windows (Toutes les fenêtres) est sélectionnée." />

Pour regrouper les fenêtres d’un projet, par exemple, choisissez **Titre de la fenêtre…**, puis **Contient** et saisissez `Atlas`. Définissez la condition pour chaque application à filtrer. Saisissez une valeur par ligne. Il suffit qu’une ligne corresponde. La recherche ne distingue pas les majuscules des minuscules.

<GuideDiagram kind="rule" caption="Une condition sur le titre Atlas réunit les deux fenêtres Atlas. Notes reste à part." />

**Titre de l’onglet…** tient compte du nom affiché sur l’onglet, même si vous l’avez modifié. **Classe de fenêtre…** est utile si le titre de la fenêtre change souvent. **Ligne de commande…** ne vérifie que les arguments de lancement, sans le chemin du programme.

WindowTabs applique la première condition qui correspond à la fenêtre de l’application. Si aucune ne correspond, il vérifie la règle **Toutes les fenêtres**, puis le [regroupement automatique](./auto-group.md).

## Une fenêtre rejoint le mauvais groupe {#troubleshooting}

- Si les fenêtres viennent de la même application, faites un clic droit sur un onglet et vérifiez **Grouper automatiquement les fenêtres**.
- Pour des applications différentes, vérifiez les règles sous **Groupes multi-applications** et la liste **Groupes créés manuellement** juste en dessous. Choisissez **Dissocier** pour supprimer un groupe manuel enregistré et séparer ses fenêtres sans les fermer.
- Après une modification, ouvrez une nouvelle fenêtre pour tester la règle. Pour détacher une fenêtre déjà groupée, faites glisser son onglet hors de la barre.

## Pour aller plus loin {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Enregistrer et restaurer un espace de travail</strong><span>Retrouvez vos groupes et leur position sur le bureau.</span></a>
<a href="./edit.html"><strong>Modifier les groupes</strong><span>Déplacez les fenêtres d’un groupe à l’autre, puis enregistrez vos modifications.</span></a>
</div>
