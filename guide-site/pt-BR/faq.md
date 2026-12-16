---
description: Resolva problemas com abas ocultas, operações de arrastar e soltar, ícones da barra de tarefas, gestos e atalhos.
---

# Perguntas frequentes

## Por que uma janela está sem a barra de abas?

Passe o ponteiro sobre a borda habitual para verificar se a barra [está oculta](./appearance.md#troubleshooting). Se ela não aparecer, confira se [as abas estão ativadas para o aplicativo](./app-tabs.md). Teste com uma janela comum. Caixas de diálogo não recebem abas.

## Por que nada acontece quando solto o mouse?

Para agrupar janelas, arraste uma **aba do WindowTabs** até a barra de abas da outra janela. Para [dividir a exibição](./split.md#drag), arraste a aba até a parte interna da borda da outra janela. Mantenha o ponteiro parado até a prévia se expandir e solte o botão. Se não conseguir soltar um arquivo, verifique as permissões dos dois aplicativos. O Windows pode impedir que você arraste arquivos de um aplicativo com permissões comuns para outro executado como administrador.

## Por que um grupo tem vários botões na barra de tarefas? {#taskbar-buttons}

Confira se a opção de [combinar ícones](./taskbar.md) está ativada. Se estiver, verifique se o WindowTabs e os aplicativos agrupados estão sendo executados com as mesmas permissões. Por exemplo, se apenas o WindowTabs estiver como administrador, saia dele e abra-o normalmente. [Relato no GitHub nº 84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Como usar gestos só no Explorador de Arquivos? {#explorer-gestures}

Deixe a opção **Usar gestos** ativada. Nas [configurações de gestos](./gestures.md), desative **Em todo lugar**. Adicione os gestos ao Explorador (`explorer.exe`) e deixe apenas esse aplicativo ativado. Se só precisa arrastar com o botão direito no Photoshop, mantenha **Em todo lugar** ativado e desative a entrada do Photoshop. [Relato no GitHub nº 125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Como manter Ctrl+número para o meu aplicativo? {#number-shortcuts}

Ative a janela do aplicativo, abra a [paleta de comandos](./palette.md) e desative **Alternar abas pelo número neste aplicativo**. Os atalhos numéricos continuam disponíveis nos outros aplicativos. [Relato no GitHub nº 5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Outras dúvidas

[Um atalho não responde](./shortcuts.md#troubleshooting) · [Faltam janelas após restaurar um espaço de trabalho](./workspace.md#missing)

## Como relatar um problema?

Abra **Configurações → Suporte**, expanda **Relatório de diagnóstico** e selecione **Copiar relatório como JSON**. Cole o relatório em um editor de texto e confira o conteúdo antes de compartilhar. Ao [relatar o problema no GitHub](https://github.com/leafOfTree/WindowTabs/issues), inclua os trechos relevantes do relatório e descreva os passos para reproduzir o problema, o resultado esperado e o que aconteceu.
