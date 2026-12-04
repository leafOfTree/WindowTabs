# 常見問題

## 為什麼視窗上沒有分頁？

先把滑鼠移到分頁列原來的邊緣，檢查[自動隱藏](./appearance.md#troubleshooting)。如果仍然沒有，開啟[應用程式規則](./app-tabs.md)，檢查這個應用程式是否啟用了分頁。用一般視窗測試，對話方塊不會顯示分頁。

## 為什麼拖進去沒有反應？

要把兩個視窗歸組，請拖曳**視窗上方的 WindowTabs 分頁**，在另一個視窗的分頁列上鬆開。要[分割畫面](./split.md#drag)，則拖到視窗邊緣內側，等預覽展開後再鬆開。如果拖的是檔案，檢查目標應用程式是否以系統管理員身分執行：Windows 會阻止一般權限的應用程式向它拖放檔案。

## 視窗已經歸組，為什麼工作列還是有多個按鈕？ {#taskbar-buttons}

先檢查目前群組是否啟用了[合併工作列圖示](./taskbar.md)。如果已經啟用，檢查 WindowTabs 和組內應用程式的執行權限。例如，若只有 WindowTabs 是以系統管理員身分啟動的，請先結束 WindowTabs，再以一般權限開啟。 [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## 怎麼只在檔案總管裡使用手勢，讓其他應用程式保留右鍵拖曳？ {#explorer-gestures}

開啟[手勢設定](./gestures.md)，關閉「全域」這一行的開關。給檔案總管（`explorer.exe`）新增手勢並啟用，只保留這一行開啟。如果只是想讓 Photoshop 保留右鍵拖曳，也可以保留全域手勢，單獨關閉 Photoshop 這一行。 [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## 怎樣把 Ctrl+數字 留給目前應用程式？ {#number-shortcuts}

切到需要使用這組按鍵的應用程式，開啟[命令面板](./palette.md)，關閉**在此應用程式中依編號切換分頁**。這樣其他應用程式仍可用數字快速鍵切換 WindowTabs 分頁。 [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## 其他問題

[快速鍵沒有反應](./shortcuts.md#troubleshooting) · [恢復工作區後缺少視窗](./workspace.md)

## 問題仍未解決？

開啟**設定 → 支援**，在**疑難排解報告**中按一下**複製 JSON 報告**。在[專案問題頁](https://github.com/leafOfTree/WindowTabs/issues)附上報告，並說明做了哪些操作、原本希望看到什麼、實際發生了什麼。
