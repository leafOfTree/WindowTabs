---
description: Consulta los comandos disponibles, ejecútalos por ID o restaura un espacio de trabajo desde PowerShell.
---

# Ejecuta comandos desde PowerShell

Abre PowerShell en la carpeta que contiene `WindowTabs.exe`. El siguiente comando muestra los comandos disponibles y sus identificadores.

```powershell
.\WindowTabs.exe --commands
```

Escribe el ID después de `--command` para ejecutar un comando. En este ejemplo se pasa a la pestaña siguiente del grupo activo.

```powershell
.\WindowTabs.exe --command next-tab
```

Los comandos que controlan ventanas actúan sobre la ventana en primer plano. Si ejecutas el ejemplo en una terminal, el comando se aplica a la propia terminal. Para cambiar de pestaña en otra ventana, mantenla en primer plano y ejecuta el comando mediante un acceso directo o una herramienta de atajos de teclado.

## Restaura un espacio de trabajo o abre varias aplicaciones a la vez

Usa `--workspaces` para ver los nombres de los espacios de trabajo guardados. Para restaurar uno, sustituye `Project A` en el primer ejemplo por su nombre. El segundo ejemplo abre el Bloc de notas y el Explorador de archivos y agrupa sus ventanas. Ejecuta el ejemplo que necesites. Ambos inician WindowTabs si aún no está en ejecución.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Consulta de comandos](./commands.md)
