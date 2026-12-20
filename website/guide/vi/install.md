---
description: Tải WindowTabs, chạy lần đầu và kiểm tra bản cập nhật.
---

# Cài đặt và cập nhật

## Tải xuống và chạy {#install}

[Tải WindowTabs.exe bản ổn định mới nhất](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe). Chuyển tệp đến thư mục bạn muốn lưu rồi nhấp đúp để chạy. Biểu tượng WindowTabs sẽ xuất hiện trên khay hệ thống. Nếu chưa thấy, hãy mở danh sách biểu tượng ẩn.

<GuideDiagram kind="tray" caption="Tìm biểu tượng có hai thẻ chồng lên nhau trong khay hệ thống." />

## Khởi động cùng Windows {#startup}

Nhấp chuột phải vào biểu tượng trên khay hệ thống, chọn **Cài đặt… → Chung** và bật **Khởi động cùng Windows**. WindowTabs sẽ chạy khi bạn đăng nhập.

## Cập nhật WindowTabs {#update}

Bấm vào số phiên bản ở cuối cửa sổ cài đặt rồi chọn **Kiểm tra ngay**. Nếu thấy nút **Tải xuống và cập nhật**, hãy bấm vào đó để cài đặt bản cập nhật. WindowTabs sẽ tự khởi động lại. Bạn cũng có thể cập nhật thủ công.

Tải tệp mới, nhấp chuột phải vào biểu tượng trên khay rồi chọn **Thoát WindowTabs**. Thay tệp `WindowTabs.exe` cũ bằng tệp mới và nhấp đúp để chạy. Các cài đặt của bạn được giữ lại.

## Gỡ WindowTabs {#remove}

Tắt **Khởi động cùng Windows** nếu đang bật. Bấm chuột phải vào biểu tượng trong khay hệ thống, chọn **Thoát WindowTabs** rồi xóa `WindowTabs.exe`.

Nếu muốn xóa cả cài đặt, hãy kiểm tra vị trí tệp trong **Cài đặt → Hỗ trợ** trước khi thoát. Đường dẫn thường là `%AppData%\WindowTabs\WindowTabsSettings.json`. Ở chế độ di động, tệp nằm cùng thư mục với tệp thực thi. Sau khi thoát, hãy xóa tệp cài đặt. Nếu trong thư mục còn có `WindowTabsSettings.json.bak` hoặc `WindowTabsSettings.txt`, hãy chuyển các tệp đó sang nơi khác để WindowTabs không tải lại cài đặt cũ vào lần khởi động sau.

## Bước tiếp theo {#next}

<div class="guide-next">
<a href="./"><strong>Tạo nhóm thẻ đầu tiên</strong><span>Nhóm Notepad và File Explorer rồi chuyển giữa hai cửa sổ.</span></a>
</div>
