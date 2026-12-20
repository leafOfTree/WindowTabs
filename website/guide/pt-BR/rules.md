---
description: Crie uma regra para agrupar janelas de vários aplicativos.
---

# Agrupe janelas de vários aplicativos com uma regra

1. Acesse **Configurações → Regras de aplicativos → Grupos com vários aplicativos** e clique em **Adicionar grupo**. Use o botão **+** na linha do grupo para adicionar aplicativos.
2. A opção **Todas as janelas** vem selecionada para cada aplicativo adicionado. Clique no nome do aplicativo no grupo para limitar quais janelas entram nele. As alterações entram em vigor na hora e podem mover janelas já abertas. Os grupos criados manualmente permanecem intactos.

<GuideScreenshot kind="cross" caption="Na interface em inglês, clicar em notepad.exe abre a lista de condições. A opção selecionada é All windows (Todas as janelas)." />

Por exemplo, para agrupar as janelas de um projeto, escolha **Título da janela…**, selecione **Contém** e digite `Atlas`. Configure a condição para cada aplicativo que quiser filtrar. Digite um valor por linha. Basta que uma das linhas corresponda, sem distinção entre maiúsculas e minúsculas.

<GuideDiagram kind="rule" caption="A condição de título Atlas reúne as duas janelas Atlas. A janela Notes permanece separada." />

**Título da aba…** usa o título exibido na aba, inclusive o nome que você deu a ela. **Classe da janela…** é útil se o título da janela muda com frequência. **Linha de comando…** verifica apenas os argumentos de inicialização e ignora o caminho do programa.

O WindowTabs aplica a primeira condição que se aplica à janela do aplicativo. Se nenhuma condição for atendida, verifica a regra **Todas as janelas** e depois o [agrupamento automático](./auto-group.md).

## Uma janela entrou no grupo errado {#troubleshooting}

- Se forem janelas do mesmo aplicativo, confira **Agrupar janelas automaticamente** no menu de uma aba.
- Se as janelas forem de aplicativos diferentes, confira as regras em **Grupos com vários aplicativos** e a lista **Grupos criados manualmente** logo abaixo. Use **Desagrupar** para remover o registro de um grupo manual e separar as janelas sem fechá-las.
- Depois de alterar uma regra, abra outra janela para testar. Para separar uma janela já agrupada, arraste a aba para fora.

## Próximos passos {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Salve e restaure um espaço de trabalho</strong><span>Recupere os grupos e as posições das janelas.</span></a>
<a href="./edit.html"><strong>Edite os grupos</strong><span>Mova janelas entre grupos e salve a nova disposição.</span></a>
</div>
