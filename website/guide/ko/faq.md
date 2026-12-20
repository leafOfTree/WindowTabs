---
description: 탭 표시줄이 보이지 않거나 끌어 놓기, 작업 표시줄, 제스처, 단축키에 문제가 있을 때 해결 방법을 확인하세요.
---

# 자주 묻는 질문

## 창에 탭이 보이지 않아요

탭이 있던 가장자리에 포인터를 올려 [자동 숨기기](./appearance.md#troubleshooting)가 켜져 있는지 확인하세요. 그래도 보이지 않으면 [앱 규칙](./app-tabs.md)에서 해당 앱의 탭을 켜세요. 대화 상자에는 탭이 붙지 않으므로 일반 창에서 확인하세요.

## 끌어다 놓아도 반응이 없어요

창을 그룹으로 묶으려면 **WindowTabs 탭**을 다른 창의 탭 표시줄로 끌어 놓으세요. [분할 보기](./split.md#drag)를 사용하려면 탭을 다른 창의 가장자리 바로 안쪽으로 끈 다음 포인터를 멈추세요. 미리 보기가 커지면 버튼을 놓으세요. 파일을 끌어 놓을 수 없다면 두 앱의 실행 권한을 확인하세요. 일반 권한으로 실행 중인 앱에서 관리자 권한으로 실행 중인 앱으로 파일을 끌어 놓으면 Windows에서 차단할 수 있습니다.

## 창을 그룹으로 묶었는데 작업 표시줄 버튼이 여러 개예요 {#taskbar-buttons}

먼저 이 그룹에서 [작업 표시줄 아이콘 합치기](./taskbar.md)가 켜져 있는지 확인하세요. 이미 켜져 있다면 WindowTabs와 그룹의 앱들이 같은 권한으로 실행 중인지 확인하세요. 예를 들어 WindowTabs만 관리자 권한으로 실행했다면 종료한 뒤 일반 권한으로 다시 실행하세요. [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## 파일 탐색기에서만 제스처를 사용하려면 어떻게 하나요? {#explorer-gestures}

**제스처 사용** 옵션은 켜 두세요. [제스처 설정](./gestures.md)에서 **전체**를 끄세요. 파일 탐색기(`explorer.exe`)에 제스처를 등록하고 파일 탐색기에서만 제스처를 켜 두세요. Photoshop에서만 원래 오른쪽 버튼 드래그를 쓰고 싶다면 전체는 켜 두고 Photoshop 항목만 끄세요. [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Ctrl+숫자를 앱 자체 단축키로 쓰려면 어떻게 하나요? {#number-shortcuts}

해당 앱으로 전환한 뒤 [명령 팔레트](./palette.md)에서 **이 앱에서 번호로 탭 전환**을 끄세요. 다른 앱에서는 계속 숫자 단축키로 탭을 전환할 수 있습니다. [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## 다른 질문

[단축키가 작동하지 않을 때](./shortcuts.md#troubleshooting) · [작업 공간을 복원한 뒤 일부 창이 없을 때](./workspace.md#missing)

## 문제가 계속되나요?

**설정 → 지원**에서 **문제 해결 보고서**를 펼치고 **보고서를 JSON으로 복사**를 선택하세요. 텍스트 편집기에 붙여넣어 내용을 확인한 뒤 공유하세요. [GitHub에 문제를 보고할 때](https://github.com/leafOfTree/WindowTabs/issues)는 보고서에서 관련 내용을 첨부하고 문제를 재현하는 단계와 예상한 결과, 실제 결과를 적어 주세요.
