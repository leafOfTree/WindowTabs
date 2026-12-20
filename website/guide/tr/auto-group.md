---
description: Yeni Dosya Gezgini pencerelerini otomatik gruplandırın ve uygulamalar arası kuralların ne zaman öncelikli olduğunu öğrenin.
---

# Aynı uygulamanın pencerelerini otomatik gruplandırın

1. Dosya Gezgini’ni açın. **Ayarlar → Uygulama kuralları** bölümünde `explorer.exe` satırındaki **Otomatik gruplandırma** kutusunu işaretleyin. **Sekmeler** kutusu da işaretlenir. Yalnızca **Sekmeler** seçeneğini açarsanız pencereler, onları bir araya getiren bir kural yoksa ayrı kalır.
2. Aynı sanal masaüstünde ikinci bir Dosya Gezgini penceresi açın. Dosya Gezgini içinde yeni bir sekme açmak gruplandırmayı tetiklemez. Bu özelliği bir WindowTabs sekmesine sağ tıklayıp **Pencereleri otomatik grupla** seçeneğiyle de açıp kapatabilirsiniz.

<GuideScreenshot kind="auto" caption="İngilizce arayüzde Dosya Gezgini için hem Tabs (Sekmeler) hem Auto-group (Otomatik gruplandırma), Not Defteri içinse yalnızca Tabs işaretlidir." />

<ProductDemo kind="auto-group" label="Dosya Gezgini pencereleri tek bir grupta toplanır. Birleşme hareketi, gruplandırmayı göstermek için videoya sonradan eklenmiştir." />

## Pencere hangi gruba katılır? {#priority}

1. WindowTabs yeniden başlatıldığında önce hâlâ açık olan pencereleri önceki gruplarına döndürmeyi dener. Yeni pencerelerde eşleşen [uygulamalar arası kurallar](./rules.md) otomatik gruplandırmadan önce uygulanır.
2. **Otomatik gruplandırma** açıksa diğer yeni pencereler aynı sanal masaüstünde uygulamanın otomatik grubuna katılır. Böyle bir grup yoksa ilk pencereyle yeni bir grup oluşturulur. Elle oluşturduğunuz gruplar ayrı kalır.
3. **Tüm pencereler** kuralı etkinken uygulamanın satırını düzenleyemezsiniz. Seçimleriniz korunur. Ayarları değiştirmek için pencere başlığı gibi bir koşul ekleyerek kuralı daraltın veya kuralı devre dışı bırakın.

## Sonraki adımlar {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Farklı uygulamaların pencerelerini bir kuralla gruplandırın</strong><span>Farklı uygulamaların pencerelerini bir kuralla aynı grupta toplayın.</span></a>
<a href="./edit.html"><strong>Grupları düzenleyin</strong><span>Pencereleri gruplar arasında taşıyıp düzeni kaydedin.</span></a>
</div>
