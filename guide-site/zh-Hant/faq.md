---
description: 排解分頁列消失、拖放無效、工作列按鈕重複，以及手勢或快速鍵衝突等問題。
---

# 常見問題

## 為什麼視窗上沒有分頁？

先將滑鼠指標移到分頁列通常所在的視窗邊緣，檢查[自動隱藏](./appearance.md#troubleshooting)。如果仍然沒有，開啟[應用程式規則](./app-tabs.md)，檢查這個應用程式是否啟用了分頁。請用一般視窗測試。對話方塊不會顯示分頁。

## 為什麼拖放後沒有反應？

若要將視窗合併成一個群組，請將 **WindowTabs 分頁**拖曳到另一個視窗的分頁列上，再放開滑鼠按鍵。若要使用[分割檢視](./split.md#drag)，請將分頁拖到另一個視窗邊緣的內側，保持不動，等預覽展開後再放開。如果無法拖放檔案，請檢查兩個應用程式的執行權限。Windows 可能會阻止您從一般權限的應用程式將檔案拖曳到以系統管理員身分執行的應用程式。

## 視窗已經在同一個群組中，為什麼工作列還是有多個按鈕？ {#taskbar-buttons}

先檢查目前群組是否啟用了[合併工作列圖示](./taskbar.md)。如果已經啟用，檢查 WindowTabs 和群組中的應用程式的執行權限。例如，若只有 WindowTabs 是以系統管理員身分啟動的，請先結束 WindowTabs，再以一般權限開啟。 [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## 怎麼只在檔案總管裡使用手勢，讓其他應用程式保留右鍵拖曳？ {#explorer-gestures}

開啟[手勢設定](./gestures.md)，保持「**使用手勢**」開啟，關閉「**全域**」。為檔案總管（`explorer.exe`）新增手勢，只開啟這個應用程式的開關。如果只是想讓 Photoshop 保留右鍵拖曳，也可以保留全域手勢，單獨關閉 Photoshop 這一行。 [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## 如何讓目前的應用程式繼續使用 Ctrl + 數字鍵？ {#number-shortcuts}

切換到要使用這組按鍵的應用程式，開啟[命令面板](./palette.md)，關閉「**在此應用程式中依編號切換分頁**」。這樣其他應用程式仍可用數字快速鍵切換 WindowTabs 分頁。 [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## 其他問題

[快速鍵沒有反應](./shortcuts.md#troubleshooting) · [還原工作區後缺少視窗](./workspace.md#missing)

## 問題仍未解決？

開啟「**設定 → 支援**」，展開「**疑難排解報告**」，按一下「**複製 JSON 報告**」。將報告貼到文字編輯器，分享前先檢查內容。在 [GitHub 上回報問題](https://github.com/leafOfTree/WindowTabs/issues)時，請附上相關的報告內容，並說明操作步驟、預期結果和實際結果。
