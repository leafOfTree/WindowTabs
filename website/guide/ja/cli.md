---
description: PowerShell でコマンドの一覧を表示し、ID を指定して実行したり、ワークスペースを復元したりします。
---

# PowerShell からコマンドを実行する

`WindowTabs.exe` があるフォルダーで PowerShell を開きます。次のコマンドを実行すると、利用できるコマンドと ID が一覧表示されます。

```powershell
.\WindowTabs.exe --commands
```

`--command` の後に実行したいコマンドの ID を指定します。下の例では、現在のグループ内で次のタブに切り替えます。

```powershell
.\WindowTabs.exe --command next-tab
```

ウィンドウを操作するコマンドは、最前面のウィンドウに適用されます。ターミナルから実行すると、ターミナル自体が対象になります。別のウィンドウでタブを切り替えるには、そのウィンドウを手前に表示した状態で、ショートカットやホットキー設定ツールから実行してください。

## ワークスペースを復元する、またはアプリをまとめて起動する

`--workspaces` で保存済みのワークスペース名を確認できます。復元するには、最初の例の `Project A` を一覧にある名前に置き換えてください。2 番目の例ではメモ帳とエクスプローラーを起動し、それぞれのウィンドウをグループにまとめます。目的に合う方を実行してください。どちらも必要に応じて WindowTabs を起動します。

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[コマンド一覧](./commands.md)
