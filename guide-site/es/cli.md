# Ejecuta comandos desde PowerShell

Abre PowerShell en la carpeta donde guardaste `WindowTabs.exe`. Para ver los comandos disponibles y sus identificadores, ejecuta lo siguiente.

```powershell
.\WindowTabs.exe --commands
```

Con WindowTabs en ejecución, puedes usar un identificador para realizar una acción. Este comando cambia a la pestaña siguiente.

```powershell
.\WindowTabs.exe --command next-tab
```

La acción se aplica a la ventana en primer plano. Si la ejecutas desde PowerShell, esa ventana será la terminal. Para usarla en otra ventana, asígnala a un acceso directo o a una herramienta de atajos de teclado.

## Restaura un espacio de trabajo o abre varias aplicaciones juntas

Sustituye `Project A` por el nombre de tu espacio de trabajo. El segundo ejemplo abre ambos programas y agrupa sus ventanas. Las dos opciones inician WindowTabs si hace falta.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Consulta de comandos](./commands.md)
