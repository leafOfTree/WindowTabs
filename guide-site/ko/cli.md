# PowerShell에서 명령 실행

`WindowTabs.exe`가 있는 폴더에서 PowerShell을 열고 다음 명령으로 사용할 수 있는 명령과 ID를 확인하세요.

```powershell
.\WindowTabs.exe --commands
```

WindowTabs가 실행 중일 때 ID로 명령을 실행할 수 있습니다. 다음 예제는 다음 탭으로 전환합니다. 명령은 맨 앞에 있는 창에 적용되므로 터미널에서 실행하면 터미널이 대상이 됩니다. 다른 창에서 쓰려면 바로 가기나 단축키 도구에 등록하세요.

```powershell
.\WindowTabs.exe --command next-tab
```

## 작업 공간 복원 또는 앱 묶어서 실행

`Project A`를 저장한 작업 공간 이름으로 바꾸세요. 두 번째 줄은 프로그램을 실행하고 새로 열린 창들을 한 그룹으로 묶습니다. 두 옵션 모두 WindowTabs가 꺼져 있어도 사용할 수 있습니다.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[명령 목록](./commands.md)
