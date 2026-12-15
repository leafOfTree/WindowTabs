<script setup>
import CommandReference from "../.vitepress/theme/CommandReference.vue"
import rows from "../.vitepress/commands/pl.json"
const labels = ["Szukaj poleceń", "Nie znaleziono poleceń.", "Kopiuj identyfikator polecenia", "Skopiowano", "Karty", "Grupy", "Widok dzielony", "Obszary robocze", "Ustawienia", "Aplikacja"]
</script>

# Lista poleceń

Szukaj według nazwy, słowa kluczowego lub identyfikatora. Kliknij identyfikator, aby go skopiować. Aby wyświetlić polecenia dostępne w zainstalowanej wersji, wpisz:

```powershell
.\WindowTabs.exe --commands
```

<CommandReference :rows="rows" :labels="labels" />
