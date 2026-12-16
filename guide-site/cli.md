---
description: List WindowTabs commands, run a command by ID and restore a workspace from PowerShell.
---

# Run commands from PowerShell

Open PowerShell in the folder that contains `WindowTabs.exe`. Run this command to list the available commands and their IDs.

```powershell
.\WindowTabs.exe --commands
```

Pass a command ID to `--command` to run it. This example switches to the next tab in the active group.

```powershell
.\WindowTabs.exe --command next-tab
```

Window commands affect the foreground window. If you run this example in a terminal, it targets the terminal itself. To switch tabs in another window, run the command from a shortcut or a hotkey tool while that window is active.

## Restore a workspace or start apps together

Use `--workspaces` to list saved workspace names. In the first example, replace `Project A` with one of those names. The second example starts Notepad and File Explorer and groups the windows they open. Run the example you need. Either one starts WindowTabs if necessary.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Command reference](./commands.md)
