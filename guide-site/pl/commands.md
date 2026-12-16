---
description: Wyszukaj polecenia WindowTabs, sprawdź ich działanie i skopiuj identyfikatory.
---

<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/pl.json"
const labels = ["Szukaj poleceń", "Nie znaleziono poleceń.", "Kopiuj identyfikator polecenia", "Skopiowano", "Karty", "Grupy", "Widok dzielony", "Obszary robocze", "Ustawienia", "Aplikacja"]
</script>

# Lista poleceń

Wyszukaj polecenie według nazwy, słowa kluczowego lub identyfikatora. Kliknij identyfikator, aby go skopiować. Poniższe polecenie programu PowerShell wyświetla listę poleceń dostępnych w Twojej wersji.

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
