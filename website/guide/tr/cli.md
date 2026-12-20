---
description: PowerShell’de komutları listeleyin, kimliğiyle bir komut çalıştırın veya çalışma alanını geri yükleyin.
---

# PowerShell üzerinden komut çalıştırın

PowerShell’i `WindowTabs.exe` dosyasının bulunduğu klasörde açın. Aşağıdaki komut, kullanılabilir komutları ve kimliklerini listeler.

```powershell
.\WindowTabs.exe --commands
```

Çalıştırmak istediğiniz komutun kimliğini `--command` seçeneğinden sonra yazın. Bu örnek, etkin grupta bir sonraki sekmeye geçer.

```powershell
.\WindowTabs.exe --command next-tab
```

Pencere komutları ön plandaki pencereyi etkiler. Örneği terminalde çalıştırırsanız komut terminal penceresine uygulanır. Başka bir pencerede sekme değiştirmek için o pencere ön plandayken komutu bir kısayol veya klavye kısayollarını yöneten bir araçla çalıştırın.

## Çalışma alanını geri yükleyin veya birden çok uygulamayı birlikte başlatın

Kayıtlı çalışma alanlarının adlarını görmek için `--workspaces` seçeneğini kullanın. İlk örnekteki `Project A` yerine geri yüklemek istediğiniz çalışma alanının adını yazın. İkinci örnek Not Defteri ile Dosya Gezgini’ni açar ve pencerelerini gruplandırır. İhtiyacınız olan komutu çalıştırın. WindowTabs çalışmıyorsa iki komut da programı başlatır.

```powershell
.\WindowTabs.exe --workspace "Project A"
```

```powershell
.\WindowTabs.exe --group notepad.exe explorer.exe
```

[Komut listesi](./commands.md)
