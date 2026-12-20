---
description: Tìm lệnh của WindowTabs, xem chức năng và sao chép ID lệnh.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/vi.json"
const labels = ["Tìm lệnh", "Không tìm thấy lệnh phù hợp.", "Sao chép mã lệnh", "Đã sao chép", "Thẻ", "Nhóm", "Chế độ chia ngăn", "Không gian làm việc", "Cài đặt", "Ứng dụng"]
</script>

# Tra cứu lệnh

Tìm theo tên, từ khóa hoặc mã lệnh. Bấm vào mã lệnh để sao chép. Chạy lệnh sau trong PowerShell để xem phiên bản của bạn hỗ trợ những lệnh nào.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
