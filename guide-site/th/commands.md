<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/th.json"
const labels = ["ค้นหาคำสั่ง", "ไม่พบคำสั่งที่ตรงกัน", "คัดลอกรหัสคำสั่ง", "คัดลอกแล้ว", "แท็บ", "กลุ่ม", "มุมมองแบบแบ่ง", "พื้นที่ทำงาน", "การตั้งค่า", "แอปพลิเคชัน"]
</script>

# รายการคำสั่ง

ค้นหาตามชื่อ คำค้น หรือรหัสคำสั่ง คลิกรหัสเพื่อคัดลอก หากต้องการดูคำสั่งของรุ่นที่ติดตั้งอยู่ ให้เรียก

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
