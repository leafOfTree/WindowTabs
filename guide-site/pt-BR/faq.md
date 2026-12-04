# Perguntas frequentes

## Por que uma janela está sem a barra de abas?

Passe o ponteiro sobre a borda habitual para verificar se a barra [está oculta](./appearance.md#troubleshooting). Se ela não aparecer, confira se [as abas estão ativadas para o aplicativo](./app-tabs.md). Teste com uma janela comum. Caixas de diálogo não recebem abas.

## Por que nada acontece quando solto o mouse?

Para agrupar, arraste **a aba do WindowTabs acima da janela** até a barra de abas da outra janela. Para [dividir a exibição](./split.md#drag), mantenha a aba logo dentro da borda até a prévia se expandir e só então solte. Se estiver arrastando um arquivo, confira as permissões. O Windows impede que um aplicativo com permissões normais solte arquivos em outro que esteja em execução como administrador.

## Por que um grupo tem vários botões na barra de tarefas? {#taskbar-buttons}

Confira se a opção de [combinar ícones](./taskbar.md) está ativada. Se estiver, verifique se o WindowTabs e os aplicativos agrupados estão sendo executados com as mesmas permissões. Por exemplo, se apenas o WindowTabs estiver como administrador, saia dele e abra-o normalmente. [Relato no GitHub nº 84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Como usar gestos só no Explorador de Arquivos? {#explorer-gestures}

Nas [configurações de gestos](./gestures.md), desative **Em todo lugar**. Adicione os gestos ao Explorador (`explorer.exe`) e deixe apenas esse aplicativo ativado. Se só precisa arrastar com o botão direito no Photoshop, mantenha **Em todo lugar** ativado e desative a entrada do Photoshop. [Relato no GitHub nº 125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Como manter Ctrl+número para o meu aplicativo? {#number-shortcuts}

Ative a janela do aplicativo, abra a [paleta de comandos](./palette.md) e desative **Alternar abas pelo número neste aplicativo**. Os atalhos numéricos continuam disponíveis nos outros aplicativos. [Relato no GitHub nº 5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Outras dúvidas

[Um atalho não responde](./shortcuts.md#troubleshooting) · [Faltam janelas após restaurar um espaço de trabalho](./workspace.md)

## Como relatar um problema?

Abra **Configurações → Suporte**. Em **Relatório de solução de problemas**, escolha **Copiar relatório como JSON**. Anexe-o a um [relato no GitHub](https://github.com/leafOfTree/WindowTabs/issues) e descreva os passos que seguiu, o que esperava e o que aconteceu.
