<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/ko.json"
const labels = ["명령 검색", "일치하는 명령이 없습니다.", "명령 ID 복사", "복사됨", "탭", "그룹", "분할 보기", "작업 공간", "설정", "앱"]
</script>

# 명령 목록

이름, 키워드 또는 명령 ID로 검색하세요. ID를 클릭하면 복사됩니다. 설치한 버전의 명령을 확인하려면 다음 명령을 실행하세요.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
