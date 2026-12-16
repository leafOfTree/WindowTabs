---
description: Farklı uygulamaların pencerelerini bir kuralla aynı grupta toplayın.
---

# Farklı uygulamaların pencerelerini bir kuralla gruplandırın

1. **Ayarlar → Uygulama kuralları → Uygulamalar arası gruplar** bölümünü açıp **Grup ekle** düğmesine tıklayın. Grup satırındaki **+** düğmesiyle uygulamaları ekleyin.
2. Eklenen her uygulama için başlangıçta **Tüm pencereler** seçilidir. Yalnızca belirli pencereleri gruba almak için gruptaki uygulama adına tıklayın. Değişiklikler hemen uygulanır ve açık pencereleri de taşıyabilir. Elle oluşturduğunuz gruplar korunur.

<GuideScreenshot kind="cross" caption="İngilizce arayüzde notepad.exe adına tıklayınca koşul listesi açılır. Burada All windows (Tüm pencereler) seçilidir." />

Örneğin bir projeye ait pencereleri bir araya getirmek için **Pencere başlığı…** menüsünden **İçerir** seçeneğini belirleyip `Atlas` yazın. Filtrelemek istediğiniz her uygulama için koşulu ayrı ayrı ayarlayın. Her satıra bir değer yazın. Büyük ve küçük harf ayrımı yapılmaz. Herhangi bir satırın eşleşmesi yeterlidir.

<GuideDiagram kind="rule" caption="Atlas başlık koşulu iki Atlas penceresini bir araya getirir. Notes penceresi dışarıda kalır." />

**Sekme başlığı…** sekmede görünen başlığı, dolayısıyla sizin verdiğiniz adı da dikkate alır. Pencere başlığı sık değişiyorsa **Pencere sınıfı…** kullanışlıdır. **Komut satırı…** yalnızca başlangıç bağımsız değişkenlerini denetler, programın yolunu dikkate almaz.

WindowTabs uygulamanın penceresiyle eşleşen ilk koşulu kullanır. Hiçbiri eşleşmezse önce **Tüm pencereler** kuralını, ardından [otomatik gruplandırma](./auto-group.md) ayarını denetler.

## Pencere yanlış gruba katıldı {#troubleshooting}

- Aynı uygulamanın pencereleri sürekli bir araya geliyorsa sekme menüsünde **Pencereleri otomatik grupla** seçeneğini kontrol edin.
- Farklı uygulamaların pencereleri birleşiyorsa **Uygulamalar arası gruplar** bölümündeki kuralları ve hemen altındaki **Elle oluşturulan gruplar** listesini kontrol edin. **Grubu çöz** komutu elle oluşturulan grubun kaydını siler ve pencereleri kapatmadan ayırır.
- Kuralı değiştirdikten sonra denemek için yeni bir pencere açın. Zaten grupta olan bir pencereyi ayırmak için sekmesini dışarı sürükleyin.

## Sonraki adımlar {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Çalışma alanını kaydedin ve geri yükleyin</strong><span>Kaydettiğiniz pencere gruplarını ve konumlarını geri yükleyin.</span></a>
<a href="./edit.html"><strong>Grupları düzenleyin</strong><span>Pencereleri gruplar arasında taşıyıp düzeni kaydedin.</span></a>
</div>
