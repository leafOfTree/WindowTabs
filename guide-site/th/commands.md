---
description: ค้นหาคำสั่งของ WindowTabs อ่านคำอธิบาย และคัดลอกรหัสคำสั่ง
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/th.json"
const labels = ["ค้นหาคำสั่ง", "ไม่พบคำสั่งที่ตรงกัน", "คัดลอกรหัสคำสั่ง", "คัดลอกแล้ว", "แท็บ", "กลุ่ม", "มุมมองแบบแบ่งหน้าจอ", "พื้นที่ทำงาน", "การตั้งค่า", "แอปพลิเคชัน"]
</script>

# รายการคำสั่ง

ค้นหาด้วยชื่อ คำค้น หรือรหัสคำสั่ง คลิกที่รหัสเพื่อคัดลอก ใช้คำสั่งด้านล่างใน PowerShell เพื่อดูว่ารุ่นที่คุณใช้อยู่รองรับคำสั่งใดบ้าง

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
