---
description: Görünmeyen sekmeler, sürükleyip bırakma, görev çubuğu düğmeleri, fare hareketleri ve kısayollarla ilgili sorunları giderin.
---

# Sık sorulan sorular

## Sekme çubuğu neden görünmüyor?

Çubuk [otomatik olarak gizlenmiş](./appearance.md#troubleshooting) olabilir. İmleci çubuğun normalde bulunduğu kenara getirin. Görünmüyorsa [uygulama için sekmelerin etkin olduğunu](./app-tabs.md) doğrulayın. Normal bir pencerede deneyin. İletişim kutularına sekme eklenmez.

## Fare düğmesini bıraktığımda neden bir şey olmuyor?

Pencereleri gruplandırmak için bir **WindowTabs sekmesini** diğer pencerenin sekme çubuğuna sürükleyin. [Bölünmüş görünüm](./split.md#drag) için sekmeyi diğer pencerenin kenarının hemen içine sürükleyin. Önizleme genişleyene kadar orada sabit tutup bırakın. Bir dosyayı bırakamıyorsanız iki uygulamanın da izinlerini kontrol edin. Windows, normal izinlerle çalışan bir uygulamadan yönetici olarak çalışan bir uygulamaya dosya bırakılmasını engelleyebilir.

## Bir grubun görev çubuğunda neden birden fazla düğmesi var? {#taskbar-buttons}

[Görev çubuğu simgelerini birleştirme](./taskbar.md) seçeneğinin açık olduğunu kontrol edin. Açıksa WindowTabs’in ve gruptaki uygulamaların aynı yetkilerle çalıştığından emin olun. Örneğin yalnızca WindowTabs yönetici olarak çalışıyorsa kapatıp normal şekilde başlatın. [GitHub bildirimi #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Fare hareketlerini yalnızca Dosya Gezgini’nde nasıl kullanırım? {#explorer-gestures}

**Hareketleri kullan** seçeneğini açık bırakın. [Hareket ayarlarında](./gestures.md) **Her yerde** seçeneğini kapatın. Hareketlerinizi Dosya Gezgini’ne (`explorer.exe`) ekleyip yalnızca bu uygulamayı etkin bırakın. Sağ düğmeyle sürüklemeyi yalnızca Photoshop’ta kullanmanız gerekiyorsa **Her yerde** seçeneğini açık bırakıp Photoshop kaydını kapatmanız yeterlidir. [GitHub bildirimi #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Ctrl+rakam kısayollarını uygulamama nasıl bırakırım? {#number-shortcuts}

İlgili uygulamanın penceresini etkinleştirin. [Komut paletini](./palette.md) açıp **Bu uygulamada sekmeleri numarayla değiştir** seçeneğini kapatın. Diğer uygulamalarda sekmeleri numarayla seçmeye devam edebilirsiniz. [GitHub bildirimi #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Diğer sorular

[Kısayol çalışmıyor](./shortcuts.md#troubleshooting) · [Çalışma alanını geri yükledikten sonra bazı pencereler eksik](./workspace.md#missing)

## Nasıl sorun bildirebilirim?

**Ayarlar → Destek** bölümünü açın, **Tanılama raporu** bölümünü genişletin ve **Raporu JSON biçiminde kopyala** seçeneğini kullanın. Raporu bir metin düzenleyicisine yapıştırıp paylaşmadan önce içeriğini kontrol edin. [GitHub’da sorun bildirirken](https://github.com/leafOfTree/WindowTabs/issues) raporun ilgili kısımlarını ekleyin. Sorunu yeniden oluşturma adımlarını, beklediğiniz sonucu ve gerçekte ne olduğunu açıklayın.
