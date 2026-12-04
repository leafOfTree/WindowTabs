# Sık sorulan sorular

## Sekme çubuğu neden görünmüyor?

Çubuk [otomatik olarak gizlenmiş](./appearance.md#troubleshooting) olabilir. İmleci çubuğun normalde bulunduğu kenara getirin. Görünmüyorsa [uygulama için sekmelerin etkin olduğunu](./app-tabs.md) doğrulayın. Normal bir pencerede deneyin. İletişim kutularına sekme eklenmez.

## Fare düğmesini bıraktığımda neden bir şey olmuyor?

Pencereleri gruplamak için **pencerenin üzerindeki WindowTabs sekmesini** diğer pencerenin sekme çubuğuna sürükleyin. [Bölünmüş görünüm](./split.md#drag) için sekmeyi pencerenin içinde, kenarın hemen yanında tutun ve önizleme genişleyince bırakın. Bir dosya sürüklüyorsanız izinleri kontrol edin. Windows, normal izinlerle çalışan bir uygulamadan yönetici olarak çalışan bir uygulamaya dosya bırakılmasını engeller.

## Bir grubun görev çubuğunda neden birden fazla düğmesi var? {#taskbar-buttons}

[Görev çubuğu simgelerini birleştirme](./taskbar.md) seçeneğinin açık olduğunu kontrol edin. Açıksa WindowTabs’in ve gruptaki uygulamaların aynı yetkilerle çalıştığından emin olun. Örneğin yalnızca WindowTabs yönetici olarak çalışıyorsa kapatıp normal şekilde başlatın. [GitHub bildirimi #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## Fare hareketlerini yalnızca Dosya Gezgini’nde nasıl kullanırım? {#explorer-gestures}

[Hareket ayarlarında](./gestures.md) **Her yerde** seçeneğini kapatın. Hareketlerinizi Dosya Gezgini’ne (`explorer.exe`) ekleyip yalnızca bu uygulamayı etkin bırakın. Sağ düğmeyle sürüklemeyi yalnızca Photoshop’ta kullanmanız gerekiyorsa **Her yerde** seçeneğini açık bırakıp Photoshop kaydını kapatmanız yeterlidir. [GitHub bildirimi #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## Ctrl+rakam kısayollarını uygulamama nasıl bırakırım? {#number-shortcuts}

İlgili uygulamanın penceresini etkinleştirin. [Komut paletini](./palette.md) açıp **Bu uygulamada sekmeleri numarayla değiştir** seçeneğini kapatın. Diğer uygulamalarda sekmeleri numarayla seçmeye devam edebilirsiniz. [GitHub bildirimi #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Diğer sorular

[Kısayol çalışmıyor](./shortcuts.md#troubleshooting) · [Çalışma alanını geri yükledikten sonra bazı pencereler eksik](./workspace.md)

## Nasıl sorun bildirebilirim?

**Ayarlar → Destek** bölümünü açın. **Tanılama raporu** altında **Raporu JSON biçiminde kopyala** seçeneğini kullanın. Raporu [GitHub’da açacağınız bildirime](https://github.com/leafOfTree/WindowTabs/issues) ekleyin. İzlediğiniz adımları, beklediğiniz sonucu ve gerçekte ne olduğunu açıklayın.
