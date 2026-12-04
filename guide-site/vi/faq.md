# Câu hỏi thường gặp

## Vì sao cửa sổ không có thanh thẻ?

Di chuột đến cạnh thường đặt thanh thẻ để kiểm tra [chế độ tự động ẩn](./appearance.md#troubleshooting). Nếu vẫn không thấy, hãy kiểm tra [ứng dụng đã được bật thẻ chưa](./app-tabs.md). Thử trên một cửa sổ thông thường vì hộp thoại không có thẻ.

## Vì sao kéo thả không có tác dụng?

Để nhóm cửa sổ, kéo **thẻ WindowTabs phía trên cửa sổ** đến thanh thẻ của cửa sổ khác. Để [chia đôi cửa sổ](./split.md#drag), giữ thẻ sát mép trong của cửa sổ và đợi khung xem trước mở hết rồi thả. Nếu đang kéo một tệp, hãy kiểm tra quyền của ứng dụng nhận tệp. Windows chặn thao tác kéo tệp từ ứng dụng chạy với quyền thông thường vào ứng dụng chạy với quyền quản trị.

## Vì sao một nhóm vẫn có nhiều nút trên thanh tác vụ? {#taskbar-buttons}

Kiểm tra [cài đặt gộp biểu tượng](./taskbar.md). Nếu đã bật, kiểm tra xem WindowTabs và các ứng dụng trong nhóm có chạy với cùng mức quyền không. Nếu chỉ WindowTabs chạy với quyền quản trị, hãy thoát rồi mở lại theo cách thông thường. [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Làm sao chỉ dùng cử chỉ trong File Explorer? {#explorer-gestures}

Trong [cài đặt cử chỉ](./gestures.md), tắt **Mọi nơi**. Thêm cử chỉ cho File Explorer (`explorer.exe`) và chỉ bật ứng dụng này. Nếu bạn chỉ cần giữ thao tác kéo bằng chuột phải trong Photoshop, hãy để **Mọi nơi** bật và tắt riêng mục Photoshop. [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Làm sao dành Ctrl + phím số cho ứng dụng? {#number-shortcuts}

Chuyển đến ứng dụng cần dùng tổ hợp đó, mở [bảng lệnh](./palette.md) và tắt **Chuyển thẻ theo số trong ứng dụng này**. Bạn vẫn có thể dùng phím số để chuyển thẻ trong các ứng dụng khác. [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Vấn đề khác

[Phím tắt không hoạt động](./shortcuts.md#troubleshooting) · [Thiếu cửa sổ sau khi khôi phục không gian làm việc](./workspace.md)

## Bạn vẫn cần trợ giúp?

Mở **Cài đặt → Hỗ trợ → Báo cáo khắc phục sự cố** và chọn **Sao chép báo cáo dưới dạng JSON**. Gửi báo cáo kèm [một issue trên GitHub](https://github.com/leafOfTree/WindowTabs/issues). Mô tả các bước bạn đã làm, kết quả mong muốn và điều thực tế xảy ra.
