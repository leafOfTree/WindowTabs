---
description: Tạo quy tắc để đưa cửa sổ của nhiều ứng dụng vào cùng một nhóm.
---

# Nhóm cửa sổ của nhiều ứng dụng theo quy tắc

1. Mở **Cài đặt → Quy tắc ứng dụng → Nhóm gồm nhiều ứng dụng** và nhấp vào **Thêm nhóm**. Dùng nút **+** trên dòng của nhóm để thêm ứng dụng.
2. Khi bạn thêm ứng dụng, tùy chọn **Tất cả cửa sổ** được chọn sẵn. Nhấp vào tên ứng dụng trong nhóm để giới hạn những cửa sổ được đưa vào nhóm. Thay đổi có hiệu lực ngay và có thể chuyển cả những cửa sổ đang mở. Các nhóm bạn tạo thủ công vẫn được giữ nguyên.

<GuideScreenshot kind="cross" caption="Trong giao diện tiếng Anh, nhấp vào notepad.exe để mở danh sách điều kiện. Tùy chọn đang được chọn là All windows (Tất cả cửa sổ)." />

Ví dụ, để nhóm các cửa sổ của một dự án, chọn **Tiêu đề cửa sổ…**, chọn **Có chứa** rồi nhập `Atlas`. Đặt điều kiện riêng cho từng ứng dụng cần lọc. Mỗi dòng nhập một giá trị. Chỉ cần khớp với một dòng bất kỳ, không phân biệt chữ hoa và chữ thường.

<GuideDiagram kind="rule" caption="Điều kiện tiêu đề Atlas đưa hai cửa sổ Atlas vào cùng một nhóm. Cửa sổ Notes vẫn nằm ngoài." />

**Tiêu đề thẻ…** dùng tiêu đề hiển thị trên thẻ, kể cả tên bạn tự đặt. **Lớp cửa sổ…** hữu ích khi tiêu đề cửa sổ thường xuyên thay đổi. **Dòng lệnh…** chỉ kiểm tra các đối số khởi chạy, không tính đường dẫn đến chương trình.

WindowTabs áp dụng điều kiện đầu tiên khớp với cửa sổ của ứng dụng. Nếu không khớp với điều kiện nào, WindowTabs kiểm tra quy tắc **Tất cả cửa sổ** rồi đến tính năng [tự động nhóm](./auto-group.md).

## Cửa sổ vào nhầm nhóm {#troubleshooting}

- Nếu các cửa sổ của cùng một ứng dụng cứ tự động vào cùng một nhóm, nhấp chuột phải vào thẻ và kiểm tra **Tự động nhóm cửa sổ**.
- Nếu các cửa sổ thuộc nhiều ứng dụng, hãy kiểm tra quy tắc trong mục **Nhóm gồm nhiều ứng dụng** và danh sách **Nhóm được tạo thủ công** bên dưới. Chọn **Tách nhóm** để xóa nhóm thủ công đã lưu và tách các cửa sổ mà vẫn giữ chúng mở.
- Sau khi sửa quy tắc, mở thêm một cửa sổ để kiểm tra. Để tách cửa sổ đang mở, kéo thẻ của nó ra ngoài.

## Bước tiếp theo {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Lưu và khôi phục không gian làm việc</strong><span>Đưa các nhóm và cửa sổ về vị trí đã lưu.</span></a>
<a href="./edit.html"><strong>Chỉnh sửa nhóm</strong><span>Chuyển cửa sổ giữa các nhóm rồi lưu bố cục mới.</span></a>
</div>
