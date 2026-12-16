---
description: Regroupez automatiquement les nouvelles fenêtres de l’Explorateur et vérifiez quelles règles sont prioritaires.
---

# Regrouper automatiquement les fenêtres d’une application

1. Ouvrez l’Explorateur de fichiers. Dans **Paramètres → Règles des applications**, cochez **Regroupement automatique** sur la ligne `explorer.exe`. La case **Onglets** est alors cochée elle aussi. Si vous cochez seulement **Onglets**, les fenêtres restent séparées, sauf si une règle les regroupe.
2. Ouvrez une deuxième fenêtre de l’Explorateur sur le même bureau virtuel. L’ouverture d’un onglet dans l’Explorateur ne déclenche pas le regroupement. Vous pouvez aussi faire un clic droit sur un onglet WindowTabs et cocher ou décocher **Grouper automatiquement les fenêtres**.

<GuideScreenshot kind="auto" caption="Dans l’interface en anglais, les cases Tabs (Onglets) et Auto-group (Regroupement automatique) sont cochées pour l’Explorateur. Seule la case Tabs est cochée pour le Bloc-notes." />

<ProductDemo kind="auto-group" label="Les fenêtres de l’Explorateur se réunissent. La transition a été ajoutée au montage pour illustrer le regroupement." />

## Quel groupe la fenêtre va-t-elle rejoindre ? {#priority}

1. Au redémarrage, WindowTabs tente d’abord de remettre les fenêtres restées ouvertes dans leurs groupes d’origine. Pour les nouvelles fenêtres, les [règles multi-applications](./rules.md) qui s’appliquent ont priorité sur le regroupement automatique.
2. Si **Regroupement automatique** est activé, les autres fenêtres rejoignent le groupe automatique de l’application sur le même bureau virtuel. S’il n’en existe pas, la première fenêtre crée un groupe. Les groupes créés à la main restent à part.
3. Si une règle active couvre **Toutes les fenêtres**, la ligne de l’application est grisée et vos choix sont conservés. Pour les modifier, limitez la règle en précisant par exemple un titre de fenêtre, ou désactivez-la.

## Pour aller plus loin {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Regrouper les fenêtres de plusieurs applications avec une règle</strong><span>Regroupez automatiquement les fenêtres de plusieurs applications.</span></a>
<a href="./edit.html"><strong>Modifier les groupes</strong><span>Déplacez les fenêtres d’un groupe à l’autre, puis enregistrez vos modifications.</span></a>
</div>
