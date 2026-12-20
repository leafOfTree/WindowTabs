---
description: Agrupe automaticamente as novas janelas do Explorador e saiba quando as regras para vários aplicativos têm prioridade.
---

# Agrupe automaticamente as janelas de um aplicativo

1. Abra o Explorador de Arquivos. Em **Configurações → Regras de aplicativos**, marque **Agrupamento automático** na linha de `explorer.exe`. A opção **Abas** também será marcada. Se você marcar apenas **Abas**, as janelas ficarão separadas, a menos que alguma regra as agrupe.
2. Abra uma segunda janela do Explorador na mesma área de trabalho virtual. Abrir outra aba no próprio Explorador não aciona o agrupamento. Você também pode clicar com o botão direito em uma aba do WindowTabs e marcar ou desmarcar **Agrupar janelas automaticamente**.

<GuideScreenshot kind="auto" caption="Na interface em inglês, as opções Tabs (Abas) e Auto-group (Agrupamento automático) estão marcadas para o Explorador. Para o Bloco de Notas, só Tabs está marcada." />

<ProductDemo kind="auto-group" label="As janelas do Explorador passam a formar um grupo. A transição foi acrescentada ao vídeo para ilustrar o agrupamento." />

## Em qual grupo a janela vai entrar? {#priority}

1. Ao reiniciar, o WindowTabs tenta primeiro devolver as janelas que continuam abertas aos grupos anteriores. Para as janelas novas, as [regras para vários aplicativos](./rules.md) aplicáveis têm prioridade sobre o agrupamento automático.
2. Com **Agrupamento automático** ativado, as demais janelas novas entram no grupo automático do aplicativo na mesma área de trabalho virtual. Se o grupo ainda não existir, a primeira janela inicia um novo grupo. Os grupos criados manualmente continuam separados.
3. Se houver uma regra ativa para **Todas as janelas**, a linha do aplicativo ficará desabilitada e suas escolhas serão mantidas. Para alterá-las, defina uma condição na regra, como o título da janela, ou desative a regra.

## Próximos passos {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Agrupe janelas de vários aplicativos com uma regra</strong><span>Crie uma regra para agrupar janelas de vários aplicativos.</span></a>
<a href="./edit.html"><strong>Edite os grupos</strong><span>Mova janelas entre grupos e salve a nova disposição.</span></a>
</div>
