# インストールと更新

## ダウンロードして起動する {#install}

[最新の安定版 WindowTabs.exe をダウンロード](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe)し、好きなフォルダーに保存し、ダブルクリックして起動します。タスクトレイに WindowTabs のアイコンが表示されたら起動完了です。見当たらない場合は、隠れているアイコンを表示してください。

<GuideDiagram kind="tray" caption="トレイの上向き矢印をクリックし、タブが2枚重なったアイコンを探します。" />

## Windows と同時に起動する {#startup}

タスクトレイのアイコンを右クリックし、**設定… → 全般** を開きます。**Windows と同時に起動** をオンにすると、サインイン時に自動で起動します。

## 新しいバージョンに更新する {#update}

新しい実行ファイルをダウンロードします。タスクトレイのアイコンを右クリックして **WindowTabs を終了** を選び、元のフォルダーの実行ファイルを置き換えて起動します。設定は引き継がれます。

## WindowTabs を削除する {#remove}

**Windows と同時に起動** がオンの場合はオフにします。タスクトレイから終了し、実行ファイルを削除します。設定も削除する場合は `%AppData%\WindowTabs\WindowTabsSettings.json` を削除してください。ポータブル構成では、設定ファイルは実行ファイルと同じフォルダーにあります。

## 次のステップ {#next}

<div class="guide-next">
<a href="./"><strong>最初のタブグループを作る</strong><span>メモ帳とエクスプローラーをまとめて、タブを切り替えてみましょう。</span></a>
</div>
