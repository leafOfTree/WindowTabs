# Run commands from PowerShell

Open PowerShell in the folder containing `WindowTabs.exe`. List the available commands and their IDs with:

```powershell
.\WindowTabs.exe --commands
```

While WindowTabs is running, use a command ID to run an action. This example switches to the next tab. Commands act on the foreground window, which is the terminal when you run them there. Use a shortcut or hotkey tool to run one while another window is in front.

```powershell
.\WindowTabs.exe --command next-tab
```

## Restore a workspace or start apps together

Replace `Project A` with the name of a saved workspace. The second example starts both programs and groups the windows they open. Both options can start WindowTabs if it isn’t running.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Command reference](./commands.md)
