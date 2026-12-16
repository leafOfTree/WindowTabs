---
description: PowerShell에서 명령 목록을 확인하고 ID로 명령을 실행하거나 작업 공간을 복원하세요.
---

# PowerShell에서 명령 실행

`WindowTabs.exe`가 있는 폴더에서 PowerShell을 여세요. 아래 명령을 실행하면 사용 가능한 명령과 각 명령의 ID가 표시됩니다.

```powershell
.\WindowTabs.exe --commands
```

`--command` 뒤에 실행할 명령의 ID를 입력하세요. 아래 예제는 현재 그룹에서 다음 탭으로 전환합니다.

```powershell
.\WindowTabs.exe --command next-tab
```

창을 제어하는 명령은 맨 앞에 있는 창에 적용됩니다. 터미널에서 실행하면 터미널 창이 대상이 됩니다. 다른 창의 탭을 전환하려면 해당 창을 활성화한 상태에서 바로 가기나 단축키 도구로 명령을 실행하세요.

## 작업 공간 복원 또는 여러 앱 함께 실행

`--workspaces`로 저장한 작업 공간 이름을 확인하세요. 작업 공간을 복원하려면 첫 번째 예제의 `Project A`를 목록에 있는 이름으로 바꾸세요. 두 번째 예제는 메모장과 파일 탐색기를 실행하고 새로 열린 창을 한 그룹으로 묶습니다. 필요한 예제만 실행하세요. 두 명령 모두 WindowTabs가 실행 중이 아니면 자동으로 시작합니다.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[명령 목록](./commands.md)
