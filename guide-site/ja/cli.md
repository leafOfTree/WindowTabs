# PowerShell から操作する

`WindowTabs.exe` のあるフォルダーで PowerShell を開き、次のコマンドで操作名と ID を確認します。

```powershell
.\WindowTabs.exe --commands
```

WindowTabs の実行中は ID を指定して操作できます。次の例は次のタブに切り替えます。操作の対象は最前面のウィンドウです。端末から実行すると端末が対象になるので、ほかのウィンドウを操作するときはショートカットやホットキーツールから実行します。

```powershell
.\WindowTabs.exe --command next-tab
```

## 配置を復元する・アプリをまとめて起動する

`Project A` は保存したワークスペース名に置き換えてください。2 行目は指定したプログラムを起動し、開いたウィンドウをまとめます。どちらも WindowTabs が起動していない状態で使えます。

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[コマンド一覧](./commands.md)
