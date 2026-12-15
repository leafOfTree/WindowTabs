# PowerShell üzerinden komut çalıştırın

PowerShell’i `WindowTabs.exe` dosyasının bulunduğu klasörde açın. Kullanılabilir komutları ve kimliklerini listelemek için şunu çalıştırın:

```powershell
.\WindowTabs.exe --commands
```

WindowTabs çalışırken bir eylemi komut kimliğiyle başlatabilirsiniz. Aşağıdaki örnek sonraki sekmeye geçer:

```powershell
.\WindowTabs.exe --command next-tab
```

Komut ön plandaki pencereyi etkiler. Terminalden çalıştırdığınızda bu pencere terminalin kendisidir. Başka bir pencere etkinken komutu çalıştırmak için bir kısayol veya kısayol tuşu aracı kullanın.

## Çalışma alanını yükleyin veya uygulamaları birlikte başlatın

`Project A` yerine kayıtlı çalışma alanınızın adını yazın. İkinci örnek iki programı başlatır ve açtıkları pencereleri gruplar. Her iki seçenek de gerekirse WindowTabs’i başlatır.

```powershell
.\WindowTabs.exe --workspace "Project A"
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Komut listesi](./commands.md)
