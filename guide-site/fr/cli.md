---
description: Affichez les commandes disponibles, exécutez une commande par son identifiant ou restaurez un espace de travail depuis PowerShell.
---

# Exécuter des commandes dans PowerShell

Ouvrez PowerShell dans le dossier qui contient `WindowTabs.exe`. La commande suivante affiche la liste des commandes disponibles et leurs identifiants.

```powershell
.\WindowTabs.exe --commands
```

Indiquez l’identifiant de la commande à exécuter après `--command`. Cet exemple passe à l’onglet suivant du groupe actif.

```powershell
.\WindowTabs.exe --command next-tab
```

Les commandes qui agissent sur une fenêtre ciblent celle qui est au premier plan. Si vous lancez cet exemple dans un terminal, la commande s’applique au terminal lui-même. Pour changer d’onglet dans une autre fenêtre, placez-la au premier plan et lancez la commande à l’aide d’un raccourci ou d’un gestionnaire de raccourcis clavier.

## Restaurer un espace de travail ou lancer plusieurs applications à la fois

Utilisez `--workspaces` pour afficher les noms des espaces de travail enregistrés. Pour en restaurer un, remplacez `Project A` dans le premier exemple par son nom. Le deuxième exemple lance le Bloc-notes et l’Explorateur de fichiers et regroupe leurs fenêtres. Exécutez l’exemple qui vous convient. Les deux démarrent WindowTabs si nécessaire.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Répertoire des commandes](./commands.md)
