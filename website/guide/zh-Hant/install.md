---
description: 下載並首次執行 WindowTabs，瞭解如何檢查更新。
---

# 安裝與更新

## 下載並執行 {#install}

[下載最新正式版 WindowTabs.exe](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe)，把檔案放到常用資料夾，按兩下執行。工作列右下角出現 WindowTabs 圖示，即表示已啟動。如果沒看到，可以展開隱藏圖示。

<GuideDiagram kind="tray" caption="按一下通知區域的向上箭頭，在展開的面板裡找兩個分頁疊在一起的圖示。" />

## 隨 Windows 啟動 {#startup}

用滑鼠右鍵按一下通知區域圖示，開啟**設定… → 一般**。開啟**隨 Windows 啟動**後，WindowTabs 會在你登入時自動執行。

## 更新版本 {#update}

在**設定**視窗底部按一下版本號碼，選擇**立即檢查**。如果看到**下載並更新**，按一下即可安裝更新，WindowTabs 會自動重新啟動。

若要手動更新，請先下載新版執行檔，再用滑鼠右鍵按一下通知區域圖示，選擇**結束 WindowTabs**。用新檔案替換原資料夾裡的 `WindowTabs.exe`，然後按兩下啟動。原有設定會保留。

## 移除 WindowTabs {#remove}

若已啟用**隨 Windows 啟動**，請先將它關閉。在通知區域的圖示上按右鍵，選擇**結束 WindowTabs**，然後刪除 `WindowTabs.exe`。

若也想移除個人設定，請在結束程式前到**設定 → 支援**查看設定檔的位置。預設路徑是 `%AppData%\WindowTabs\WindowTabsSettings.json`。使用可攜模式時，設定檔與程式位於同一個資料夾。結束程式後刪除設定檔。若同一個資料夾內還有 `WindowTabsSettings.json.bak` 或 `WindowTabsSettings.txt`，請將它們移到別處，以免下次啟動時重新載入舊設定。

## 下一步 {#next}

<div class="guide-next">
<a href="./"><strong>建立第一個分頁群組</strong><span>把記事本和檔案總管放進一組，試著在兩個分頁間切換。</span></a>
</div>
