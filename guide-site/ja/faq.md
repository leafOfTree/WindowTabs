# よくある質問

## ウィンドウにタブが表示されません

タブがあった辺にポインターを合わせて、[自動的に隠れていないか](./appearance.md#troubleshooting)確認します。表示されない場合は、[アプリのルール](./app-tabs.md)でそのアプリのタブを有効にしてください。ダイアログにはタブが付かないので、通常のウィンドウで試します。

## ドラッグしても反応しません

グループにまとめるには、**ウィンドウの上にある WindowTabs のタブ**を別のウィンドウのタブバーにドロップします。[分割表示](./split.md#drag)にするには、端の少し内側でプレビューが広がるまで待ってから放します。ファイルをドラッグしている場合は、相手のアプリの実行権限を確認してください。通常の権限のアプリから管理者権限のアプリへのファイルのドロップは Windows によって制限されます。

## グループにまとめてもタスクバーのボタンが複数残ります {#taskbar-buttons}

このグループで[タスクバーアイコンをまとめる設定](./taskbar.md)が有効か確認してください。有効なら、WindowTabs と各アプリの実行権限を確認します。WindowTabs だけを管理者として起動している場合は、いったん終了し、通常どおり起動し直してください。 [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## エクスプローラーだけでジェスチャーを使うには？ {#explorer-gestures}

[ジェスチャー設定](./gestures.md)で「全体」をオフにします。エクスプローラー（`explorer.exe`）にジェスチャーを登録し、その項目だけをオンにしてください。Photoshop だけで通常の右ドラッグを使いたい場合は、「全体」をオンにしたまま Photoshop の項目をオフにできます。 [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Ctrl＋数字をアプリ本来の操作に使うには？ {#number-shortcuts}

対象のアプリに切り替え、[コマンドパレット](./palette.md)で「このアプリのタブを番号で切り替え」をオフにします。ほかのアプリでは引き続き番号でタブを切り替えられます。 [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## そのほかの質問

[ショートカットが反応しない](./shortcuts.md#troubleshooting) · [ワークスペースの復元後にウィンドウが足りない](./workspace.md)

## 解決しない場合

**設定 → サポート** の **トラブルシューティング レポート** で **レポートを JSON としてコピー** を選びます。[GitHub の Issue](https://github.com/leafOfTree/WindowTabs/issues) にレポートを添え、操作手順、期待した結果、実際の結果を書いてください。
