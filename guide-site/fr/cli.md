# Exécuter des commandes dans PowerShell

Ouvrez PowerShell dans le dossier de `WindowTabs.exe`. Cette commande affiche les actions disponibles et leurs identifiants.

```powershell
.\WindowTabs.exe --commands
```

Lorsque WindowTabs est lancé, utilisez un identifiant pour exécuter une action. Cet exemple passe à l’onglet suivant.

```powershell
.\WindowTabs.exe --command next-tab
```

L’action s’applique à la fenêtre au premier plan. Depuis PowerShell, il s’agit du terminal. Pour viser une autre fenêtre, déclenchez la commande depuis un raccourci ou un outil de raccourcis clavier.

## Restaurer un espace ou lancer plusieurs applications

Remplacez `Project A` par le nom d’un espace enregistré. Le second exemple lance les deux programmes et réunit leurs fenêtres. Ces deux options démarrent aussi WindowTabs si nécessaire.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Répertoire des commandes](./commands.md)
