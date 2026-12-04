# Chạy lệnh từ PowerShell

Mở PowerShell trong thư mục chứa `WindowTabs.exe`. Để xem các lệnh và mã lệnh tương ứng, chạy:

```powershell
.\WindowTabs.exe --commands
```

Khi WindowTabs đang chạy, dùng mã lệnh để thực hiện thao tác. Ví dụ sau chuyển đến thẻ kế tiếp:

```powershell
.\WindowTabs.exe --command next-tab
```

Lệnh tác động lên cửa sổ đang ở phía trước. Nếu chạy trực tiếp trong PowerShell thì đó là cửa sổ PowerShell. Để tác động lên cửa sổ khác, bạn có thể gán lệnh cho lối tắt hoặc công cụ phím nóng rồi kích hoạt khi đang ở cửa sổ cần dùng.

## Khôi phục bố cục hoặc mở ứng dụng cùng nhóm

Thay `Project A` bằng tên không gian làm việc đã lưu. Lệnh thứ hai mở Notepad và File Explorer rồi đưa các cửa sổ mới vào cùng một nhóm. Cả hai lệnh đều có thể khởi động WindowTabs nếu chương trình chưa chạy.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Tra cứu lệnh](./commands.md)
