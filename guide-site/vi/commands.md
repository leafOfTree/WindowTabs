<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/vi.json"
const labels = ["Tìm lệnh", "Không tìm thấy lệnh phù hợp.", "Sao chép mã lệnh", "Đã sao chép", "Thẻ", "Nhóm", "Chế độ chia đôi", "Không gian làm việc", "Cài đặt", "Ứng dụng"]
</script>

# Tra cứu lệnh

Tìm theo tên, từ khóa hoặc mã lệnh. Nhấp vào mã để sao chép. Để xem danh sách lệnh của phiên bản đang dùng, chạy:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
