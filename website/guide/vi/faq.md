---
description: Khắc phục sự cố về thẻ bị ẩn, thao tác kéo thả, nút trên thanh tác vụ, cử chỉ và phím tắt.
---

# Câu hỏi thường gặp

## Vì sao cửa sổ không có thanh thẻ?

Di chuột đến cạnh thường đặt thanh thẻ để kiểm tra [chế độ tự động ẩn](./appearance.md#troubleshooting). Nếu vẫn không thấy, hãy kiểm tra [ứng dụng đã được bật thẻ chưa](./app-tabs.md). Thử trên một cửa sổ thông thường vì hộp thoại không có thẻ.

## Vì sao kéo thả không có tác dụng?

Để nhóm cửa sổ, kéo **thẻ WindowTabs** đến thanh thẻ của cửa sổ kia rồi thả. Để [chia ngăn](./split.md#drag), kéo thẻ vào sát mép phía trong của cửa sổ kia. Giữ yên đến khi phần xem trước mở rộng rồi thả chuột. Nếu không thả được tệp, hãy kiểm tra quyền của hai ứng dụng. Windows có thể chặn thao tác thả tệp từ ứng dụng chạy với quyền thông thường vào ứng dụng chạy với quyền quản trị.

## Vì sao một nhóm vẫn có nhiều nút trên thanh tác vụ? {#taskbar-buttons}

Kiểm tra [cài đặt gộp biểu tượng](./taskbar.md). Nếu đã bật, kiểm tra xem WindowTabs và các ứng dụng trong nhóm có chạy với cùng mức quyền không. Nếu chỉ WindowTabs chạy với quyền quản trị, hãy thoát rồi mở lại theo cách thông thường. [GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Làm sao chỉ dùng cử chỉ trong File Explorer? {#explorer-gestures}

Giữ tùy chọn **Dùng cử chỉ** ở trạng thái bật. Trong [cài đặt cử chỉ](./gestures.md), tắt **Mọi nơi**. Thêm cử chỉ cho File Explorer (`explorer.exe`) và chỉ bật ứng dụng này. Nếu bạn chỉ cần giữ thao tác kéo bằng chuột phải trong Photoshop, hãy để **Mọi nơi** bật và tắt riêng mục Photoshop. [GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Làm sao dành Ctrl + phím số cho ứng dụng? {#number-shortcuts}

Chuyển đến ứng dụng cần dùng tổ hợp đó, mở [bảng lệnh](./palette.md) và tắt **Chuyển thẻ theo số trong ứng dụng này**. Bạn vẫn có thể dùng phím số để chuyển thẻ trong các ứng dụng khác. [GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Vấn đề khác

[Phím tắt không hoạt động](./shortcuts.md#troubleshooting) · [Thiếu cửa sổ sau khi khôi phục không gian làm việc](./workspace.md#missing)

## Bạn vẫn cần trợ giúp?

Mở **Cài đặt → Hỗ trợ**, mở rộng mục **Báo cáo chẩn đoán** rồi chọn **Sao chép báo cáo dưới dạng JSON**. Dán báo cáo vào trình soạn thảo văn bản và kiểm tra nội dung trước khi chia sẻ. Khi [báo lỗi trên GitHub](https://github.com/leafOfTree/WindowTabs/issues), hãy gửi kèm phần liên quan của báo cáo, nêu các bước để tái hiện lỗi, kết quả mong đợi và kết quả thực tế.
