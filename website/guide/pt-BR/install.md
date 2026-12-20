---
description: Baixe o WindowTabs, execute-o pela primeira vez e verifique se há atualizações.
---

# Instalação e atualização

## Baixe e execute {#install}

[Baixe a versão estável mais recente do WindowTabs.exe](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe), mova o arquivo para a pasta onde pretende mantê-lo e clique duas vezes para executar. Procure o ícone do WindowTabs na área de notificação da barra de tarefas. Se necessário, abra a lista de ícones ocultos.

<GuideDiagram kind="tray" caption="Entre os ícones ocultos, procure o desenho de duas abas sobrepostas." />

## Inicie com o Windows {#startup}

Clique com o botão direito no ícone e abra **Configurações… → Geral**. Ative **Iniciar com o Windows** para abrir o programa ao entrar na sua conta.

## Atualize a versão {#update}

Clique no número da versão na parte inferior da janela de configurações e escolha **Verificar agora**. Se aparecer o botão **Baixar e atualizar**, clique nele para instalar a atualização. O WindowTabs será reiniciado. Você também pode atualizar o programa manualmente.

Baixe o novo executável. No menu do ícone, escolha **Sair do WindowTabs**. Substitua o arquivo `WindowTabs.exe` pelo novo e abra-o. Suas configurações serão mantidas.

## Remova o WindowTabs {#remove}

Desative **Iniciar com o Windows** se a opção estiver ativa. Clique com o botão direito no ícone da área de notificação, escolha **Sair do WindowTabs** e exclua `WindowTabs.exe`.

Se também quiser remover suas configurações, confira o local do arquivo em **Configurações → Suporte** antes de sair. O caminho habitual é `%AppData%\WindowTabs\WindowTabsSettings.json`. No modo portátil, o arquivo fica na mesma pasta do executável. Depois de sair, exclua o arquivo de configurações. Se encontrar `WindowTabsSettings.json.bak` ou `WindowTabsSettings.txt` nessa pasta, mova esses arquivos para outro local. Caso contrário, o WindowTabs poderá carregar as configurações antigas ao iniciar novamente.

## Próximos passos {#next}

<div class="guide-next">
<a href="./"><strong>Crie seu primeiro grupo de abas</strong><span>Reúna o Bloco de Notas e o Explorador na mesma barra.</span></a>
</div>
