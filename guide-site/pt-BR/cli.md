# Execute comandos no PowerShell

Abra o PowerShell na pasta de `WindowTabs.exe`. Para listar os comandos disponíveis e os respectivos IDs, execute:

```powershell
.\WindowTabs.exe --commands
```

Com o WindowTabs em execução, use o ID para realizar uma ação. Este exemplo alterna para a próxima aba:

```powershell
.\WindowTabs.exe --command next-tab
```

O comando atua na janela em primeiro plano. Se você executá-lo no terminal, essa janela será o próprio terminal. Para usá-lo em outra janela, acione-o por um atalho ou por uma ferramenta de teclas de atalho.

## Restaure um espaço ou abra aplicativos juntos

Substitua `Project A` pelo nome de um espaço salvo. O segundo exemplo inicia os dois programas e agrupa as janelas que eles abrem. Ambas as opções iniciam o WindowTabs se necessário.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Referência de comandos](./commands.md)
