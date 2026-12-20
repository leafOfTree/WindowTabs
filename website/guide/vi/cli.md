---
description: Xem danh sách lệnh, chạy lệnh theo ID hoặc khôi phục không gian làm việc từ PowerShell.
---

# Chạy lệnh từ PowerShell

Mở PowerShell trong thư mục chứa `WindowTabs.exe`. Lệnh sau liệt kê các lệnh có sẵn cùng với mã của từng lệnh.

```powershell
.\WindowTabs.exe --commands
```

Nhập mã lệnh sau `--command` để chạy lệnh tương ứng. Ví dụ này chuyển sang thẻ tiếp theo trong nhóm đang hoạt động.

```powershell
.\WindowTabs.exe --command next-tab
```

Các lệnh điều khiển cửa sổ tác động đến cửa sổ ở phía trước. Nếu bạn chạy ví dụ này trong cửa sổ dòng lệnh, lệnh sẽ tác động đến chính cửa sổ đó. Để chuyển thẻ trong cửa sổ khác, hãy đưa cửa sổ đó lên trước rồi chạy lệnh bằng lối tắt hoặc công cụ quản lý phím tắt.

## Khôi phục không gian làm việc hoặc mở nhiều ứng dụng cùng lúc

Dùng `--workspaces` để xem tên các không gian làm việc đã lưu. Trong ví dụ đầu tiên, thay `Project A` bằng tên không gian làm việc cần khôi phục. Ví dụ thứ hai mở Notepad và File Explorer rồi đưa hai cửa sổ vào cùng một nhóm. Hãy chạy lệnh bạn cần. Cả hai lệnh đều tự khởi động WindowTabs nếu chương trình chưa chạy.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Tra cứu lệnh](./commands.md)
