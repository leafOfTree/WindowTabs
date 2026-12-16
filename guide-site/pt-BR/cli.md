---
description: Liste os comandos, execute um comando pelo ID ou restaure um espaço de trabalho no PowerShell.
---

# Execute comandos no PowerShell

Abra o PowerShell na pasta que contém `WindowTabs.exe`. O comando a seguir lista os comandos disponíveis e os respectivos IDs.

```powershell
.\WindowTabs.exe --commands
```

Digite o ID do comando depois de `--command` para executá-lo. Este exemplo muda para a próxima aba do grupo ativo.

```powershell
.\WindowTabs.exe --command next-tab
```

Os comandos que controlam janelas atuam na janela em primeiro plano. Se você executar o exemplo no terminal, o comando será aplicado ao próprio terminal. Para mudar de aba em outra janela, mantenha essa janela em primeiro plano e execute o comando com um atalho ou um gerenciador de atalhos de teclado.

## Restaure um espaço de trabalho ou abra vários aplicativos ao mesmo tempo

Use `--workspaces` para listar os nomes dos espaços de trabalho salvos. Para restaurar um deles, substitua `Project A` no primeiro exemplo pelo nome desejado. O segundo exemplo abre o Bloco de Notas e o Explorador de Arquivos e agrupa as janelas dos dois programas. Execute o exemplo de que precisar. Os dois iniciam o WindowTabs se ele ainda não estiver em execução.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Referência de comandos](./commands.md)
