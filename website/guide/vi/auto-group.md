---
description: Tự động nhóm cửa sổ File Explorer mới và tìm hiểu khi nào quy tắc nhóm nhiều ứng dụng được ưu tiên.
---

# Tự động nhóm các cửa sổ của cùng một ứng dụng

1. Mở File Explorer. Trong **Cài đặt → Quy tắc ứng dụng**, đánh dấu **Tự động nhóm** ở dòng `explorer.exe`. Tùy chọn **Thẻ** cũng sẽ được bật. Nếu chỉ bật **Thẻ**, các cửa sổ vẫn tách riêng, trừ khi có quy tắc nhóm chúng lại.
2. Mở cửa sổ File Explorer thứ hai trên cùng màn hình nền ảo. Mở thêm thẻ trong File Explorer sẽ không kích hoạt tính năng nhóm cửa sổ. Bạn cũng có thể nhấp chuột phải vào thẻ WindowTabs rồi chọn **Tự động nhóm cửa sổ** để bật hoặc tắt tính năng này.

<GuideScreenshot kind="auto" caption="Trong giao diện tiếng Anh, File Explorer được đánh dấu cả Tabs (Thẻ) và Auto-group (Tự động nhóm), còn Notepad chỉ được đánh dấu Tabs." />

<ProductDemo kind="auto-group" label="Các cửa sổ File Explorer nhập vào một nhóm. Hiệu ứng chuyển động được thêm vào video để minh họa." />

## Cửa sổ sẽ vào nhóm nào? {#priority}

1. Khi khởi động lại, WindowTabs sẽ thử đưa các cửa sổ còn mở về nhóm cũ trước. Với cửa sổ mới, [quy tắc nhóm nhiều ứng dụng](./rules.md) phù hợp được ưu tiên hơn tính năng tự động nhóm.
2. Khi bật **Tự động nhóm**, những cửa sổ mới không khớp với quy tắc nào sẽ vào nhóm tự động của ứng dụng trên cùng màn hình nền ảo. Nếu chưa có nhóm như vậy, cửa sổ đầu tiên sẽ tạo nhóm mới. Các nhóm bạn tạo thủ công vẫn tách riêng.
3. Khi có quy tắc đang bật áp dụng cho **Tất cả cửa sổ**, bạn không thể chỉnh sửa dòng của ứng dụng. Các lựa chọn vẫn được giữ nguyên. Muốn thay đổi, hãy thêm điều kiện như tiêu đề cửa sổ hoặc tắt quy tắc đó.

## Bước tiếp theo {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Nhóm cửa sổ của nhiều ứng dụng theo quy tắc</strong><span>Tạo quy tắc để đưa cửa sổ của nhiều ứng dụng vào cùng một nhóm.</span></a>
<a href="./edit.html"><strong>Chỉnh sửa nhóm</strong><span>Chuyển cửa sổ giữa các nhóm rồi lưu bố cục mới.</span></a>
</div>
