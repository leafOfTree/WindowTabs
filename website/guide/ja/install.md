---
description: WindowTabs のダウンロードから初回起動、更新の確認までの手順を紹介します。
---

# インストールと更新

## ダウンロードして起動する {#install}

[最新の安定版 WindowTabs.exe をダウンロード](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe)して任意のフォルダーに保存し、ダブルクリックして起動します。タスクトレイに WindowTabs のアイコンが表示されたら起動完了です。見当たらない場合は、隠れているアイコンを表示してください。

<GuideDiagram kind="tray" caption="トレイの上向き矢印をクリックし、タブが 2 枚重なったアイコンを探します。" />

## Windows と同時に起動する {#startup}

タスクトレイのアイコンを右クリックし、**設定… → 全般** を開きます。**Windows と同時に起動** をオンにすると、サインイン時に自動で起動します。

## 新しいバージョンに更新する {#update}

**設定** 画面の下部にあるバージョン番号をクリックし、**今すぐ確認** を選びます。**ダウンロードして更新** が表示されたら、選択して更新をインストールします。WindowTabs は自動的に再起動します。手動でも更新できます。

新しい実行ファイルをダウンロードします。タスクトレイのアイコンを右クリックして **WindowTabs を終了** を選び、元のフォルダーの実行ファイルを置き換えて起動します。設定は引き継がれます。

## WindowTabs を削除する {#remove}

**Windows と同時に起動** がオンの場合はオフにします。タスクトレイのアイコンを右クリックして **WindowTabs を終了** を選び、`WindowTabs.exe` を削除します。

設定も削除する場合は、終了前に **設定 → サポート** で設定ファイルの場所を確認してください。通常は `%AppData%\WindowTabs\WindowTabsSettings.json` です。ポータブルモードでは実行ファイルと同じフォルダーにあります。終了後に設定ファイルを削除します。同じフォルダーに `WindowTabsSettings.json.bak` や `WindowTabsSettings.txt` が残っていると、次回起動時に以前の設定が読み込まれることがあるため、別の場所に移動しておきます。

## 次のステップ {#next}

<div class="guide-next">
<a href="./"><strong>最初のタブグループを作る</strong><span>メモ帳とエクスプローラーをまとめて、タブを切り替えてみましょう。</span></a>
</div>
