<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/ja.json"
const labels = ["コマンドを検索", "一致するコマンドがありません。", "コマンド ID をコピー", "コピーしました", "タブ", "グループ", "分割表示", "ワークスペース", "設定", "アプリ"]
</script>

# コマンド一覧

名前、キーワード、またはコマンド ID で検索できます。ID をクリックするとコピーできます。インストール済みのバージョンの一覧を確認するコマンド：

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
