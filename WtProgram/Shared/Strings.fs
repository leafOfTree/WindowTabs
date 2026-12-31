namespace Bemo

/// Caption, description and extra search words (synonyms not already in the caption or
/// description) of one entry in SettingsCatalog.
type SettingText = { caption:LocalizedText; description:LocalizedText; keywords:LocalizedText }

/// Every user-visible text, in every supported language. Show one with `tr`.
/// Text with values filled in is a function, so the format is written once per language.
module Strings =
#if RELEASE_NOTES
    /// Replace for each release. Only the draft generator needs these translations.
    let releaseSummary =
        { en="## What's new\n- Alt+Tab responds more reliably after style changes.\n- Opening search keeps items steadier and highlights are easier to read on glass."
          zh="## 新功能\n- 切换样式后，Alt+Tab 响应更可靠。\n- 打开搜索时列表更稳定，玻璃背景上的高亮文字更易读。"
          zhHant="## 新功能\n- 切換樣式後，Alt+Tab 回應更穩定。\n- 開啟搜尋時項目較少移動，玻璃背景上的醒目文字更易讀。"
          ja="## 新機能\n- スタイル変更後も Alt+Tab が安定して反応します。\n- 検索を開いたときに項目がずれにくくなり、ガラス背景で強調表示が読みやすくなりました。"
          ar="## الميزات الجديدة\n- أصبح Alt+Tab أكثر استجابة بعد تغيير النمط.\n- تقل حركة العناصر عند فتح البحث ويسهل قراءة النص المميز على الخلفية الزجاجية."
          ko="## 새로운 기능\n- 스타일 변경 후에도 Alt+Tab이 안정적으로 작동합니다.\n- 검색을 열 때 항목이 덜 움직이고 유리 배경에서 강조된 글자가 더 잘 보입니다."
          id="## Fitur baru\n- Alt+Tab merespons lebih konsisten setelah gaya diubah.\n- Posisi item lebih stabil saat pencarian dibuka dan teks yang disorot lebih mudah dibaca pada latar kaca."
          de="## Neuerungen\n- Alt+Tab reagiert nach einem Stilwechsel zuverlässiger.\n- Beim Öffnen der Suche verrutschen Einträge seltener. Hervorhebungen sind auf Glas besser lesbar."
          es="## Novedades\n- Alt+Tab responde mejor tras cambiar de estilo.\n- Los elementos se mueven menos al abrir la búsqueda y el texto resaltado se lee mejor sobre el fondo de cristal."
          fr="## Nouveautés\n- Alt+Tab réagit de façon plus fiable après un changement de style.\n- Les éléments bougent moins à l’ouverture de la recherche et le texte surligné est plus lisible sur fond de verre."
          it="## Novità\n- Alt+Tab risponde in modo più affidabile dopo un cambio di stile.\n- Gli elementi si spostano meno quando si apre la ricerca e il testo evidenziato è più leggibile sullo sfondo in vetro."
          nl="## Nieuw\n- Alt+Tab reageert betrouwbaarder na een stijlwijziging.\n- Items verschuiven minder bij het openen van de zoekfunctie en gemarkeerde tekst is beter leesbaar op glas."
          pl="## Nowości\n- Alt+Tab działa pewniej po zmianie stylu.\n- Elementy mniej się przesuwają po otwarciu wyszukiwania, a wyróżniony tekst jest czytelniejszy na szklanym tle."
          pt="## Novidades\n- Alt+Tab responde com mais consistência após a mudança de estilo.\n- Os itens se deslocam menos ao abrir a busca e o texto destacado fica mais legível no fundo de vidro."
          vi="## Tính năng mới\n- Alt+Tab phản hồi ổn định hơn sau khi đổi kiểu.\n- Các mục ít dịch chuyển hơn khi mở tìm kiếm và văn bản được tô sáng dễ đọc hơn trên nền kính."
          tr="## Yenilikler\n- Stil değişikliğinden sonra Alt+Tab daha güvenilir çalışır.\n- Arama açıldığında öğeler daha az kayar ve vurgulanan metin cam arka planda daha kolay okunur."
          ru="## Что нового\n- Alt+Tab надёжнее работает после смены стиля.\n- При открытии поиска элементы меньше смещаются, а выделенный текст лучше читается на стеклянном фоне."
          uk="## Що нового\n- Alt+Tab надійніше працює після зміни стилю.\n- Коли відкривається пошук, елементи менше зміщуються, а виділений текст легше читати на скляному тлі."
          hi="## नई सुविधाएँ\n- शैली बदलने के बाद Alt+Tab ज़्यादा भरोसेमंद ढंग से काम करता है।\n- खोज खोलने पर आइटम कम खिसकते हैं और काँच जैसी पृष्ठभूमि पर हाइलाइट किया गया टेक्स्ट पढ़ना आसान है।"
          th="## มีอะไรใหม่\n- Alt+Tab ตอบสนองได้สม่ำเสมอขึ้นหลังเปลี่ยนรูปแบบ\n- รายการขยับน้อยลงเมื่อเปิดการค้นหา และอ่านข้อความที่เน้นบนพื้นหลังแบบกระจกได้ง่ายขึ้น" } |> LocalizedText.ofRecord
#else
    let private loc = LocalizedText.key
    let private inlineLoc = LocalizedText.ofRecord
    let private none = LocalizedText.empty

    module FocusTimer =
        let timer = loc "FocusTimer.timer"
        let minutes = loc "FocusTimer.minutes"
        let start = loc "FocusTimer.start"
        let range = loc "FocusTimer.range"
        let pomodoro = loc "FocusTimer.pomodoro"
        let cycle = loc "FocusTimer.cycle"
        let rest = loc "FocusTimer.rest"
        let takeBreak = loc "FocusTimer.takeBreak"
        let finished = loc "FocusTimer.finished"
        let pause = loc "FocusTimer.pause"
        let resume = loc "FocusTimer.resume"
        let stop = loc "FocusTimer.stop"
        let command = { caption=loc "FocusTimer.command"; description=loc "Tags.focus"; keywords=pomodoro }

    module Tags =
        let section = loc "Tags.section"
        let titleMenu = loc "Tags.titleMenu"
        let private searchTerms = loc "Tags.keywords"
        let focus = loc "Tags.focus"
        let dots = { caption=loc "Tags.dots"; description=loc "Tags.dotsHelp"; keywords=focus }
        let background = { caption=loc "Tags.background"; description=loc "Tags.minimizeHelp"; keywords=focus }
        let mask = loc "Tags.mask"
        let minimizeOnFocus = loc "Tags.minimizeOnFocus"
        let maskOpacity = { caption=loc "Tags.maskOpacity"; description=loc "Tags.maskHelp"; keywords=focus }
        let addFocus = loc "Tags.addFocus"
        let removeFocus = loc "Tags.removeFocus"
        let exit = loc "Tags.exit"
        let add = loc "Tags.add"
        let window = loc "Tags.window"
        let edit = { caption=loc "Tags.edit"; description=loc "Tags.tagHelp"; keywords=searchTerms }
        let assign = { edit with caption=loc "Tags.assign" }
        let manage = { caption=loc "Tags.manage"; description=loc "Tags.tagHelp"; keywords=searchTerms }
        let search = { caption=loc "Tags.search"; description=loc "Tags.tagHelp"; keywords=searchTerms }
        let altTab = { caption=loc "Tags.altTab"; description=loc "Tags.altTabHelp"; keywords=searchTerms }
        let toggleFocus = { caption=loc "Tags.toggleFocus"; description=loc "Tags.toggleHelp"; keywords=loc "Tags.stop" }
        let addCurrent = { caption=loc "Tags.addCurrent"; description=loc "Tags.addCurrentHelp"; keywords=focus }
        let peek = { caption=loc "Tags.peek"; description=loc "Tags.peekHelp"; keywords=focus }
        let focusWindow = { caption=loc "Tags.focusWindow"; description=loc "Tags.exitHint"; keywords=focus }
        let focusGroup = { caption=loc "Tags.focusGroup"; description=loc "Tags.exitHint"; keywords=focus }
        let focusTag = { caption=loc "Tags.focusTag"; description=loc "Tags.exitHint"; keywords=focus }
        let thisGroup = loc "Tags.thisGroup"
        let byTag = loc "Tags.byTag"
        let extendWindow = { caption=loc "Tags.extendWindow"; description=loc "Tags.exitHint"; keywords=focus }
        let extendGroup = { caption=loc "Tags.extendGroup"; description=loc "Tags.exitHint"; keywords=focus }
        let extendTag = { caption=loc "Tags.extendTag"; description=loc "Tags.exitHint"; keywords=focus }
        let stop = { caption=loc "Tags.stop"; description=loc "Tags.exitHint"; keywords=focus }
        let exitHint = loc "Tags.exitHint"
        let create = loc "Tags.create"
        let rename = loc "Tags.rename"
        let color = loc "Tags.color"
        let delete = loc "Tags.delete"
        let nameHint = loc "Tags.nameHint"
        let duplicate = loc "Tags.duplicate"
        let empty = loc "Tags.empty"
        let cannotEdit = loc "Tags.cannotEdit"
        let noWindows = loc "Tags.noWindows"
        let needTwo = loc "Tags.needTwo"
        let removeWindow = loc "Tags.removeWindow"
        let chooseWindows = loc "Tags.chooseWindows"
        let doneLabel = loc "Tags.done"
        let defaultName number = { ar=sprintf "وسم %d" number; de=sprintf "Tag %d" number; en=sprintf "Tag %d" number;
                                   es=sprintf "Etiqueta %d" number; fr=sprintf "Étiquette %d" number; hi=sprintf "टैग %d" number;
                                   id=sprintf "Tag %d" number; it=sprintf "Tag %d" number; ja=sprintf "タグ %d" number;
                                   ko=sprintf "태그 %d" number; nl=sprintf "Tag %d" number; pl=sprintf "Tag %d" number;
                                   pt=sprintf "Tag %d" number; ru=sprintf "Метка %d" number; th=sprintf "แท็ก %d" number;
                                   tr=sprintf "Etiket %d" number; uk=sprintf "Мітка %d" number; vi=sprintf "Thẻ %d" number;
                                   zhHant=sprintf "標記 %d" number; zh=sprintf "标记 %d" number } |> inlineLoc
        let find = loc "Tags.find"
        let cycle = loc "Tags.cycle"
        let show = loc "Tags.show"
        let minimize = loc "Tags.minimize"
        let merge = loc "Tags.merge"
        let rules = loc "Tags.rules"
        let app = loc "Tags.app"
        let title = loc "Tags.title"
        let path = loc "Tags.path"
        let document = loc "Tags.document"
        let removeRule = loc "Tags.removeRule"
        let ruleHint = loc "Tags.ruleHint"

    module GroupTemplates =
        let unreadable = loc "GroupTemplates.unreadable"
        let locationUnavailable =
            loc "GroupTemplates.locationUnavailable"
        let saveAsTemplate = loc "GroupTemplates.saveAsTemplate"
        let launchNewGroup = loc "GroupTemplates.launchNewGroup"
        let captureFailed = loc "GroupTemplates.captureFailed"
        let saving = loc "GroupTemplates.saving"
        let saveFromGroup = loc "GroupTemplates.saveFromGroup"
        let description = loc "GroupTemplates.description"
        let choose = loc "GroupTemplates.choose"
        let defaultName number = { en=sprintf "Group template %d" number; zh=sprintf "分组模板 %d" number; ja=sprintf "グループテンプレート %d" number;
                                   ar=sprintf "قالب المجموعة %d" number; ko=sprintf "그룹 템플릿 %d" number; zhHant=sprintf "群組範本 %d" number;
                                   es=sprintf "Plantilla de grupo %d" number; fr=sprintf "Modèle de groupe %d" number; de=sprintf "Gruppenvorlage %d" number;
                                   pt=sprintf "Modelo de grupo %d" number; it=sprintf "Modello di gruppo %d" number; ru=sprintf "Шаблон группы %d" number;
                                   hi=sprintf "समूह टेम्पलेट %d" number; id=sprintf "Templat grup %d" number; vi=sprintf "Mẫu nhóm %d" number;
                                   tr=sprintf "Grup şablonu %d" number; pl=sprintf "Szablon grupy %d" number; nl=sprintf "Groepssjabloon %d" number;
                                   th=sprintf "แม่แบบกลุ่ม %d" number; uk=sprintf "Шаблон групи %d" number } |> inlineLoc
        let items = loc "GroupTemplates.items"
        let addItem = loc "GroupTemplates.addItem"
        let removeItem = loc "GroupTemplates.removeItem"
        let item number = { en=sprintf "Item %d" number; zh=sprintf "项目 %d" number; ja=sprintf "項目 %d" number; ar=sprintf "العنصر %d" number;
                            ko=sprintf "항목 %d" number; zhHant=sprintf "項目 %d" number; es=sprintf "Elemento %d" number; fr=sprintf "Élément %d" number;
                            de=sprintf "Element %d" number; pt=sprintf "Item %d" number; it=sprintf "Elemento %d" number;
                            ru=sprintf "Элемент %d" number; hi=sprintf "आइटम %d" number; id=sprintf "Item %d" number; vi=sprintf "Mục %d" number;
                            tr=sprintf "Öğe %d" number; pl=sprintf "Element %d" number; nl=sprintf "Item %d" number; th=sprintf "รายการ %d" number;
                            uk=sprintf "Елемент %d" number } |> inlineLoc
        let title = loc "GroupTemplates.title"
        let save = loc "GroupTemplates.save"
        let openGroup = loc "GroupTemplates.openGroup"
        let manage = loc "GroupTemplates.manage"
        let edit = loc "GroupTemplates.edit"
        let delete = loc "GroupTemplates.delete"
        let target = loc "GroupTemplates.target"
        let arguments = loc "GroupTemplates.arguments"
        let addFolder = loc "GroupTemplates.addFolder"
        let chooseDirectory = loc "GroupTemplates.chooseDirectory"
        let directory = loc "GroupTemplates.directory"
        let help = loc "GroupTemplates.help"
        let invalid = loc "GroupTemplates.invalid"
        let grouped count total =
            let noun = if total=1 then "window" else "windows"
            { en=sprintf "%d of %d %s grouped." count total noun; zh=sprintf "共 %d 个窗口，已归组 %d 个。" total count;
              zhHant=sprintf "共 %d 個視窗，已分組 %d 個。" total count; ja=sprintf "%d 個中 %d 個のウィンドウをグループ化しました。" total count;
              ko=sprintf "창 %d개 중 %d개를 그룹화했습니다." total count; ar=sprintf "النوافذ التي جُمعت: %d من %d" count total;
              es=sprintf "Ventanas agrupadas: %d/%d" count total; fr=sprintf "Fenêtres groupées : %d/%d" count total;
              de=sprintf "Gruppierte Fenster: %d/%d" count total; pt=sprintf "Janelas agrupadas: %d/%d" count total;
              it=sprintf "Finestre raggruppate: %d/%d" count total; ru=sprintf "Сгруппировано окон: %d/%d" count total;
              hi=sprintf "समूह में जोड़ी गई विंडो: %d/%d" count total; id=sprintf "Jendela yang dikelompokkan: %d/%d" count total;
              vi=sprintf "Cửa sổ đã nhóm: %d/%d" count total; tr=sprintf "Gruplanan pencere: %d/%d" count total;
              pl=sprintf "Zgrupowane okna: %d/%d" count total; nl=sprintf "Gegroepeerde vensters: %d/%d" count total;
              th=sprintf "หน้าต่างที่จัดกลุ่มแล้ว: %d/%d" count total; uk=sprintf "Згруповано вікон: %d/%d" count total } |> inlineLoc
        let waitingForWindows pending =
            let text = if pending=1 then "Waiting for 1 more window…" else sprintf "Waiting for %d more windows…" pending
            { en=text; zh=sprintf "还在等待 %d 个窗口…" pending; zhHant=sprintf "仍在等候 %d 個視窗…" pending;
              ja=sprintf "あと %d 個のウィンドウを待っています…" pending; ko=sprintf "창 %d개를 더 기다리는 중…" pending;
              ar=sprintf "عدد النوافذ التي ما زالت قيد الانتظار: %d…" pending; es=sprintf "Ventanas pendientes: %d…" pending;
              fr=sprintf "Fenêtres en attente : %d…" pending; de=sprintf "Ausstehende Fenster: %d…" pending;
              pt=sprintf "Janelas pendentes: %d…" pending; it=sprintf "Finestre in attesa: %d…" pending;
              ru=sprintf "Ожидание окон: %d…" pending; hi=sprintf "बाकी विंडो: %d…" pending;
              id=sprintf "Jendela yang ditunggu: %d…" pending; vi=sprintf "Cửa sổ đang chờ: %d…" pending;
              tr=sprintf "Beklenen pencere: %d…" pending; pl=sprintf "Oczekujące okna: %d…" pending;
              nl=sprintf "Resterende vensters: %d…" pending; th=sprintf "หน้าต่างที่รออยู่: %d…" pending;
              uk=sprintf "Очікування вікон: %d…" pending } |> inlineLoc
        let newTabFailed app =
            { en=sprintf "Couldn’t open a new tab · %s" app; zh=sprintf "新建标签失败 · %s" app;
              zhHant=sprintf "新增分頁失敗 · %s" app; ja=sprintf "新しいタブを開けませんでした · %s" app;
              ar=sprintf "تعذر فتح علامة تبويب جديدة · %s" app; ko=sprintf "새 탭을 열 수 없음 · %s" app;
              id=sprintf "Tidak dapat membuka tab baru · %s" app;
              de=sprintf "Neuer Tab konnte nicht geöffnet werden · %s" app;
              es=sprintf "No se pudo abrir una pestaña nueva · %s" app;
              fr=sprintf "Impossible d’ouvrir un nouvel onglet · %s" app;
              it=sprintf "Impossibile aprire una nuova scheda · %s" app;
              nl=sprintf "Nieuw tabblad openen mislukt · %s" app;
              pl=sprintf "Nie udało się otworzyć nowej karty · %s" app;
              pt=sprintf "Não foi possível abrir uma nova aba · %s" app; vi=sprintf "Không thể mở thẻ mới · %s" app;
              tr=sprintf "Yeni sekme açılamadı · %s" app; ru=sprintf "Не удалось открыть новую вкладку · %s" app;
              uk=sprintf "Не вдалося відкрити нову вкладку · %s" app; hi=sprintf "नया टैब नहीं खुल सका · %s" app;
              th=sprintf "เปิดแท็บใหม่ไม่ได้ · %s" app } |> inlineLoc
        let newTabTimeout seconds =
            { en=sprintf "WindowTabs waited %d seconds but found no new window to add to this group." seconds;
              zh=sprintf "等待 %d 秒后，WindowTabs 仍未找到可加入当前分组的新窗口。" seconds;
              zhHant=sprintf "等候 %d 秒後，WindowTabs 仍找不到可加入目前群組的新視窗。" seconds;
              ja=sprintf "%d 秒待ちましたが、このグループに追加できる新しいウィンドウが見つかりませんでした。" seconds;
              ar=sprintf "انتظر WindowTabs لمدة %d ث دون العثور على نافذة جديدة لإضافتها إلى المجموعة." seconds;
              ko=sprintf "%d초 동안 기다렸지만 이 그룹에 추가할 새 창을 찾지 못했습니다." seconds;
              id=sprintf "Setelah %d detik, WindowTabs tidak menemukan jendela baru untuk ditambahkan ke grup ini." seconds;
              de=sprintf "Nach %d Sekunden hat WindowTabs kein neues Fenster für diese Gruppe gefunden." seconds;
              es=sprintf "Tras %d segundos, WindowTabs no encontró ninguna ventana nueva para añadir al grupo." seconds;
              fr=sprintf "Après %d secondes, WindowTabs n’a trouvé aucune nouvelle fenêtre à ajouter au groupe." seconds;
              it=sprintf "Dopo %d secondi, WindowTabs non ha trovato nuove finestre da aggiungere al gruppo." seconds;
              nl=sprintf "Na %d seconden heeft WindowTabs geen nieuw venster voor deze groep gevonden." seconds;
              pl=sprintf "Po %d s WindowTabs nie znalazł nowego okna do dodania do tej grupy." seconds;
              pt=sprintf "Após %d segundos, o WindowTabs não encontrou uma nova janela para adicionar ao grupo." seconds;
              vi=sprintf "Sau %d giây, WindowTabs không tìm thấy cửa sổ mới để thêm vào nhóm này." seconds;
              tr=sprintf "WindowTabs %d saniye bekledi ancak gruba eklenecek yeni bir pencere bulamadı." seconds;
              ru=sprintf "За %d с WindowTabs не нашёл нового окна для добавления в группу." seconds;
              uk=sprintf "За %d с WindowTabs не знайшов нового вікна для додавання до групи." seconds;
              hi=sprintf "%d सेकंड इंतज़ार के बाद भी WindowTabs को इस समूह में जोड़ने के लिए कोई नई विंडो नहीं मिली।" seconds;
              th=sprintf "WindowTabs รอ %d วินาทีแล้วแต่ไม่พบหน้าต่างใหม่ที่จะเพิ่มลงในกลุ่มนี้" seconds } |> inlineLoc
        let noWindow seconds =
            { en=sprintf "No matching new window appeared within %d seconds." seconds; zh=sprintf "%d 秒内未找到匹配的新窗口。" seconds;
              zhHant=sprintf "%d 秒內未出現符合條件的新視窗。" seconds; es=sprintf "No apareció ninguna ventana nueva que coincidiera en %d segundos." seconds;
              fr=sprintf "Aucune nouvelle fenêtre correspondante n’est apparue dans le délai de %d s." seconds;
              de=sprintf "Innerhalb von %d Sekunden ist kein passendes neues Fenster erschienen." seconds;
              pt=sprintf "Nenhuma nova janela correspondente apareceu em %d segundos." seconds;
              it=sprintf "Nessuna nuova finestra corrispondente è comparsa entro %d secondi." seconds;
              ru=sprintf "За %d с подходящее новое окно не появилось." seconds; hi=sprintf "%d सेकंड के भीतर मेल खाने वाली कोई नई विंडो नहीं खुली।" seconds;
              id=sprintf "Tidak ada jendela baru yang cocok dalam %d detik." seconds;
              vi=sprintf "Không có cửa sổ mới phù hợp nào xuất hiện trong vòng %d giây." seconds;
              tr=sprintf "%d saniye içinde eşleşen yeni bir pencere açılmadı." seconds; pl=sprintf "W ciągu %d s nie pojawiło się nowe pasujące okno." seconds;
              nl=sprintf "Er is binnen %d seconden geen passend nieuw venster verschenen." seconds; th=sprintf "ไม่มีหน้าต่างใหม่ที่ตรงกันปรากฏขึ้นภายใน %d วินาที" seconds;
              uk=sprintf "За %d с відповідне нове вікно не з’явилося." seconds;
              ja=sprintf "%d 秒以内に条件に合う新しいウィンドウが表示されませんでした。" seconds; ko=sprintf "%d초 안에 조건에 맞는 새 창이 나타나지 않았습니다." seconds;
              ar=sprintf "لم تظهر نافذة جديدة مطابقة خلال %d ثانية." seconds } |> inlineLoc
        let groupClosed = loc "GroupTemplates.groupClosed"
        let alreadyOpen = loc "GroupTemplates.alreadyOpen"
        let leftGroup = loc "GroupTemplates.leftGroup"
        let groupUnconfirmed = loc "GroupTemplates.groupUnconfirmed"
        let attachFailed = loc "GroupTemplates.attachFailed"
        let unknownApp = loc "GroupTemplates.unknownApp"
        let sourceTab number = { en=sprintf "Tab %d" number; zh=sprintf "第 %d 个标签" number; zhHant=sprintf "第 %d 個分頁" number;
                                 es=sprintf "Pestaña %d" number; fr=sprintf "Onglet %d" number; de=sprintf "Tab %d" number; pt=sprintf "Aba %d" number;
                                 it=sprintf "Scheda %d" number; ru=sprintf "Вкладка %d" number; hi=sprintf "टैब %d" number; id=sprintf "Tab %d" number;
                                 vi=sprintf "Thẻ %d" number; tr=sprintf "Sekme %d" number; pl=sprintf "Karta %d" number; nl=sprintf "Tabblad %d" number;
                                 th=sprintf "แท็บ %d" number; uk=sprintf "Вкладка %d" number; ja=sprintf "タブ %d" number; ko=sprintf "탭 %d" number;
                                 ar=sprintf "علامة التبويب %d" number } |> inlineLoc
        let hostOnly = loc "GroupTemplates.hostOnly"
        let missingTarget = loc "GroupTemplates.missingTarget"
        let editNotSaved = loc "GroupTemplates.editNotSaved"
        let noneSaved = loc "GroupTemplates.noneSaved"
        let partiallySaved count total =
            { en=sprintf "%d of %d items saved. Skipped items are listed below." count total;
              zh=sprintf "共 %d 项，已保存 %d 项。以下项目已跳过。" total count; zhHant=sprintf "共 %d 項，已儲存 %d 項。已略過下列項目。" total count;
              es=sprintf "Elementos guardados: %d/%d. Los elementos omitidos se muestran a continuación." count total;
              fr=sprintf "Éléments enregistrés : %d/%d. Les éléments ignorés sont indiqués ci-dessous." count total;
              de=sprintf "Gespeicherte Elemente: %d/%d. Übersprungene Elemente sind unten aufgeführt." count total;
              pt=sprintf "Itens salvos: %d/%d. Os itens ignorados estão listados abaixo." count total;
              it=sprintf "Elementi salvati: %d/%d. Gli elementi ignorati sono elencati di seguito." count total;
              ru=sprintf "Сохранено элементов: %d/%d. Пропущенные элементы перечислены ниже." count total;
              hi=sprintf "सहेजे गए आइटम: %d/%d. छोड़े गए आइटम नीचे दिए गए हैं।" count total;
              id=sprintf "Item tersimpan: %d/%d. Item yang dilewati tercantum di bawah ini." count total;
              vi=sprintf "Đã lưu %d/%d mục. Các mục bị bỏ qua được liệt kê bên dưới." count total;
              tr=sprintf "Kaydedilen öğeler: %d/%d. Atlanan öğeler aşağıda listelenmiştir." count total;
              pl=sprintf "Zapisane elementy: %d/%d. Pominięte elementy wymieniono poniżej." count total;
              nl=sprintf "Opgeslagen items: %d/%d. De overgeslagen items staan hieronder." count total;
              th=sprintf "บันทึกแล้ว %d/%d รายการ รายการที่ข้ามจะแสดงด้านล่าง" count total;
              uk=sprintf "Збережено елементів: %d/%d. Пропущені елементи наведено нижче." count total;
              ja=sprintf "保存した項目: %d/%d。スキップした項目は以下のとおりです。" count total;
              ko=sprintf "저장된 항목: %d/%d. 건너뛴 항목은 아래에 표시됩니다." count total;
              ar=sprintf "العناصر المحفوظة: %d/%d. ترد العناصر التي تم تخطيها أدناه." count total } |> inlineLoc
        let packageDirectory = loc "GroupTemplates.packageDirectory"
        let text caption = { caption=caption; description=help; keywords=title }

    module Common =
        let ok = loc "Common.ok"
        let cancel = loc "Common.cancel"
        let save = loc "Common.save"
        let edit = loc "Common.edit"
        let refresh = loc "Common.refresh"
        let name = loc "Common.name"
        let title = loc "Common.title"
        let left = loc "Common.left"
        let top = loc "Common.top"
        let bottom = loc "Common.bottom"
        let center = loc "Common.center"
        let right = loc "Common.right"
        let never = loc "Common.never"
        let whenMaximized = loc "Common.whenMaximized"
        let always = loc "Common.always"
        let operationFailed = loc "Common.operationFailed"

    module Messages =
        let alreadyRunning = loc "Messages.alreadyRunning"
        let couldNotContinue = loc "Messages.couldNotContinue"
        let settingsSaveFailed = loc "Messages.settingsSaveFailed"
        let unableToSaveSettings path details =
            { en=sprintf "Unable to save settings to %s.\nYour changes are still in memory. WindowTabs will try to save them again the next time you change a setting or exit.\n\n%s" path details
              zh=sprintf "无法将设置保存到 %s。\n更改仍保留在内存中。下次修改设置或退出时，WindowTabs 会再次尝试保存。\n\n%s" path details
              zhHant=sprintf "無法將設定儲存到 %s。\n變更仍保留在記憶體中。下次修改設定或結束程式時，WindowTabs 會再次嘗試儲存。\n\n%s" path details;
              es=sprintf "No se pudo guardar la configuración en %s.\nTus cambios siguen en la memoria. WindowTabs volverá a intentar guardarlos la próxima vez que cambies un ajuste o salgas del programa.\n\n%s" path details;
              fr=sprintf "Impossible d’enregistrer les paramètres dans %s.\nVos modifications restent en mémoire. WindowTabs réessaiera de les enregistrer à la prochaine modification des paramètres ou à la fermeture du programme.\n\n%s" path details;
              de=sprintf "Die Einstellungen konnten nicht in %s gespeichert werden.\nIhre Änderungen bleiben im Speicher. Wenn Sie das nächste Mal eine Einstellung ändern oder WindowTabs beenden, versucht WindowTabs erneut, die Änderungen zu speichern.\n\n%s" path details;
              pt=sprintf "Não foi possível salvar as configurações em %s.\nAs alterações continuam na memória. O WindowTabs tentará salvá-las novamente na próxima vez que você alterar uma configuração ou sair do programa.\n\n%s" path details;
              it=sprintf "Impossibile salvare le impostazioni in %s.\nLe modifiche restano in memoria. WindowTabs proverà di nuovo a salvarle alla prossima modifica delle impostazioni o all’uscita dal programma.\n\n%s" path details;
              ru=sprintf "Не удалось сохранить настройки в %s.\nИзменения остаются в памяти. При следующем изменении настроек или при выходе из программы WindowTabs снова попытается их сохранить.\n\n%s" path details;
              hi=sprintf "%s में सेटिंग सहेजी नहीं जा सकीं।\nआपके बदलाव अभी मेमोरी में हैं। अगली बार जब आप कोई सेटिंग बदलेंगे या प्रोग्राम बंद करेंगे, तो WindowTabs इन्हें फिर से सहेजने की कोशिश करेगा।\n\n%s" path details;
              id=sprintf "Tidak dapat menyimpan pengaturan ke %s.\nPerubahan Anda masih ada di memori. WindowTabs akan mencoba menyimpannya lagi saat Anda mengubah pengaturan berikutnya atau keluar dari program.\n\n%s" path details;
              vi=sprintf "Không thể lưu cài đặt vào %s.\nCác thay đổi vẫn còn trong bộ nhớ. WindowTabs sẽ thử lưu lại khi bạn thay đổi cài đặt lần tới hoặc thoát chương trình.\n\n%s" path details;
              tr=sprintf "Ayarlar %s konumuna kaydedilemedi.\nDeğişiklikleriniz hâlâ bellekte. Bir ayarı yeniden değiştirdiğinizde veya programdan çıktığınızda WindowTabs değişiklikleri kaydetmeyi tekrar deneyecek.\n\n%s" path details;
              pl=sprintf "Nie można zapisać ustawień w pliku %s.\nZmiany pozostają w pamięci. Przy kolejnej zmianie ustawień lub przy zamykaniu programu WindowTabs ponownie spróbuje je zapisać.\n\n%s" path details;
              nl=sprintf "Kan de instellingen niet opslaan in %s.\nUw wijzigingen blijven in het geheugen. WindowTabs probeert ze opnieuw op te slaan zodra u weer een instelling wijzigt of het programma afsluit.\n\n%s" path details;
              th=sprintf "บันทึกการตั้งค่าลงใน %s ไม่ได้\nการเปลี่ยนแปลงยังอยู่ในหน่วยความจำ WindowTabs จะลองบันทึกอีกครั้งเมื่อคุณแก้ไขการตั้งค่าครั้งถัดไปหรือออกจากโปรแกรม\n\n%s" path details;
              uk=sprintf "Не вдалося зберегти налаштування у файлі %s.\nЗміни залишаються в пам’яті. Коли ви знову зміните налаштування або вийдете з програми, WindowTabs ще раз спробує зберегти зміни.\n\n%s" path details;
              ja=sprintf "設定を %s に保存できませんでした。\n変更内容はメモリに残っています。次に設定を変更したとき、または WindowTabs を終了するときに、もう一度保存を試みます。\n\n%s" path details
              ar=sprintf "تعذّر حفظ الإعدادات في %s.\nلا تزال تغييراتك في الذاكرة. سيحاول WindowTabs حفظها مرة أخرى في المرة التالية التي تغيّر فيها أحد الإعدادات أو تخرج من البرنامج.\n\n%s" path details
              ko=sprintf "설정을 %s에 저장할 수 없습니다.\n변경 내용은 메모리에 남아 있습니다. 다음에 설정을 변경하거나 WindowTabs를 종료할 때 다시 저장을 시도합니다.\n\n%s" path details } |> inlineLoc
        let settingsError = loc "Messages.settingsError"
        let errorLoadingSettings path details =
            { en=sprintf "Error loading settings.\n\nFix or remove the file %s.\n\nDetails: %s" path details
              zh=sprintf "读取设置出错。\n\n请修复或删除文件 %s。\n\n详细信息：%s" path details
              zhHant=sprintf "載入設定時發生錯誤。\n\n請修復或刪除檔案 %s。\n\n詳細資訊：%s" path details;
              es=sprintf "Error al cargar la configuración.\n\nCorrige o elimina el archivo %s.\n\nDetalles: %s" path details;
              fr=sprintf "Erreur lors du chargement des paramètres.\n\nCorrigez ou supprimez le fichier %s.\n\nDétails : %s" path details;
              de=sprintf "Fehler beim Laden der Einstellungen.\n\nKorrigieren oder entfernen Sie die Datei %s.\n\nDetails: %s" path details;
              pt=sprintf "Erro ao carregar as configurações.\n\nCorrija ou remova o arquivo %s.\n\nDetalhes: %s" path details;
              it=sprintf "Errore durante il caricamento delle impostazioni.\n\nCorreggi o rimuovi il file %s.\n\nDettagli: %s" path details;
              ru=sprintf "Ошибка загрузки настроек.\n\nИсправьте или удалите файл %s.\n\nПодробности: %s" path details;
              hi=sprintf "सेटिंग लोड करने में त्रुटि।\n\nफ़ाइल %s को ठीक करें या हटाएँ।\n\nविवरण: %s" path details;
              id=sprintf "Gagal memuat pengaturan.\n\nPerbaiki atau hapus file %s.\n\nDetail: %s" path details;
              vi=sprintf "Lỗi khi tải cài đặt.\n\nHãy sửa hoặc xóa tệp %s.\n\nChi tiết: %s" path details;
              tr=sprintf "Ayarlar yüklenirken hata oluştu.\n\n%s dosyasını düzeltin veya silin.\n\nAyrıntılar: %s" path details;
              pl=sprintf "Błąd wczytywania ustawień.\n\nNapraw lub usuń plik %s.\n\nSzczegóły: %s" path details;
              nl=sprintf "Fout bij het laden van instellingen.\n\nHerstel of verwijder het bestand %s.\n\nDetails: %s" path details;
              th=sprintf "เกิดข้อผิดพลาดในการโหลดการตั้งค่า\n\nโปรดแก้ไขหรือลบไฟล์ %s\n\nรายละเอียด: %s" path details;
              uk=sprintf "Помилка завантаження налаштувань.\n\nВиправте або видаліть файл %s.\n\nПодробиці: %s" path details;
              ja=sprintf "設定の読み込み中にエラーが発生しました。\n\nファイル %s を修正または削除してください。\n\n詳細: %s" path details
              ar=sprintf "حدث خطأ أثناء تحميل الإعدادات.\n\nأصلح الملف %s أو احذفه.\n\nالتفاصيل: %s" path details
              ko=sprintf "설정을 불러오는 중 오류가 발생했습니다.\n\n%s 파일을 수정하거나 삭제하세요.\n\n세부 정보: %s" path details } |> inlineLoc

    /// Tray icon menu.
    module Updates =
        let prereleases =
            loc "Updates.prereleases"
        let prereleaseHint =
            loc "Updates.prereleaseHint"
        let skip = loc "Updates.skip"
        let reminders = loc "Updates.reminders"
        let skipped = loc "Updates.skipped"
        let saveOnly = loc "Updates.saveOnly"
        let save = loc "Updates.save"
        let downloaded = loc "Updates.downloaded"
        let saved = loc "Updates.saved"
        let title = loc "Updates.title"
        let available = loc "Updates.available"
        let check = loc "Updates.check"
        let checking = loc "Updates.checking"
        let latest = loc "Updates.latest"
        let failed = loc "Updates.failed"
        let download = loc "Updates.download"
        let install = loc "Updates.install"
        let installed = loc "Updates.installed"
        let restartHint = loc "Updates.restartHint"
        let connecting = loc "Updates.connecting"
        let downloading = loc "Updates.downloading"
        let verifying = loc "Updates.verifying"
        let installFailed = loc "Updates.installFailed"
        let openRelease = loc "Updates.openRelease"
        let automatic = loc "Updates.automatic"
        let description = loc "Updates.description"

    module Tray =
        let exit = loc "Tray.exit"
        let errorTitle = loc "Tray.errorTitle"
        let errorText = loc "Tray.errorText"

    /// Tab context menu.
    module MagicCards =
        let fileExplorer = loc "MagicCards.fileExplorer"
        let window = loc "MagicCards.window"

    module SwitchScope =
        let group = loc "SwitchScope.group"

    module TabMenu =
        let globalBorder =
            loc "TabMenu.globalBorder"
        let useGlobalSettings = loc "TabMenu.useGlobalBorder"
        let useGlobalBorder = useGlobalSettings
        let withValue (caption:LocalizedText) (value:LocalizedText) =
            LocalizedText.dynamic (fun code ->
                let label = caption.forLanguage code
                let name = value.forLanguage code
                match code with
                | "zh" | "zh-Hant" | "ja" -> sprintf "%s（%s）" label name
                | _ -> sprintf "%s (%s)" label name)
        let useGlobalValue = withValue useGlobalBorder
        let borderPreview =
            loc "TabMenu.borderPreview"
        let borderThickness =
            loc "TabMenu.borderThickness"
        let borderCornerRadius =
            loc "TabMenu.borderCornerRadius"
        let borderBehavior =
            loc "TabMenu.borderBehavior"
        let borderTabs =
            loc "TabMenu.borderTabs"
        let borderActiveOnly =
            loc "TabMenu.borderActiveOnly"
        let borderOpacityUnit =
            loc "TabMenu.borderOpacityUnit"
        let borderInvalid =
            loc "TabMenu.borderInvalid"
        let borderHex =
            loc "TabMenu.borderHex"
        let borderMatch =
            loc "TabMenu.borderMatch"
        let borderCornerHint =
            loc "TabMenu.borderCornerHint"
        let borderAutoRadius =
            loc "TabMenu.borderAutoRadius"
        let borderRadiusSummary n =
            { en=sprintf "Radius %d" n; zh=sprintf "圆角半径 %d" n; zhHant=sprintf "圓角半徑 %d" n; ja=sprintf "半径 %d" n; ko=sprintf "반경 %d" n;
              es=sprintf "Radio de %d" n; fr=sprintf "Rayon de %d" n; de=sprintf "Radius %d" n; pt=sprintf "Raio de %d" n;
              it=sprintf "Raggio di %d" n; ru=sprintf "Радиус %d" n; uk=sprintf "Радіус %d" n; nl=sprintf "Straal %d" n;
              pl=sprintf "Promień %d" n; tr=sprintf "Yarıçap %d" n; id=sprintf "Radius %d" n; vi=sprintf "Bán kính %d" n;
              ar=sprintf "نصف القطر %d" n; hi=sprintf "त्रिज्या %d" n; th=sprintf "รัศมี %d" n } |> inlineLoc
        let borderOpacity =
            loc "TabMenu.borderOpacity"
        let borderPercent n =
            { en=sprintf "%d%%" n; zh=sprintf "%d%%" n; zhHant=sprintf "%d%%" n; ja=sprintf "%d%%" n; ko=sprintf "%d%%" n; es=sprintf "%d %%" n;
              fr=sprintf "%d %%" n; de=sprintf "%d %%" n; pt=sprintf "%d%%" n; it=sprintf "%d%%" n; ru=sprintf "%d %%" n; uk=sprintf "%d %%" n;
              nl=sprintf "%d%%" n; pl=sprintf "%d %%" n; tr=sprintf "%%%d" n; id=sprintf "%d%%" n; vi=sprintf "%d%%" n; ar=sprintf "%d%%" n;
              hi=sprintf "%d%%" n; th=sprintf "%d%%" n } |> inlineLoc
        let showGroupBorder =
            loc "TabMenu.showGroupBorder"
        let groupBorder =
            loc "TabMenu.groupBorder"
        let borderWidth =
            loc "TabMenu.borderWidth"
        let borderColor =
            loc "TabMenu.borderColor"
        let borderAuto =
            loc "TabMenu.borderAuto"
        let borderOff =
            loc "TabMenu.borderOff"
        let borderEdit =
            loc "TabMenu.borderEdit"
        let borderPalette =
            loc "TabMenu.borderPalette"
        let borderRadius =
            loc "TabMenu.borderRadius"
        let borderReset =
            loc "TabMenu.borderReset"
        let borderPixels n =
            { en=sprintf "%d px" n; zh=sprintf "%d 像素" n; zhHant=sprintf "%d 像素" n; ja=sprintf "%d px" n; ko=sprintf "%d px" n; es=sprintf "%d px" n;
              fr=sprintf "%d px" n; de=sprintf "%d px" n; pt=sprintf "%d px" n; it=sprintf "%d px" n; ru=sprintf "%d пкс" n; uk=sprintf "%d пкс" n;
              nl=sprintf "%d px" n; pl=sprintf "%d px" n; tr=sprintf "%d px" n; id=sprintf "%d px" n; vi=sprintf "%d px" n; ar=sprintf "%d بكسل" n;
              hi=sprintf "%d px" n; th=sprintf "%d px" n } |> inlineLoc
        let borderSquare =
            loc "TabMenu.borderSquare"
        let borderSample =
            loc "TabMenu.borderSample"
        let borderPinned =
            loc "TabMenu.borderPinned"
        let borderSingle =
            loc "TabMenu.borderSingle"
        let taskbarIcon = loc "TabMenu.taskbarIcon"
        let iconDocument = loc "TabMenu.iconDocument"
        let iconDrive = loc "TabMenu.iconDrive"
        let iconPrinter = loc "TabMenu.iconPrinter"
        let iconRecycle = loc "TabMenu.iconRecycle"
        let setTabIcon = loc "TabMenu.setTabIcon"
        let setTaskbarIcon = loc "TabMenu.setTaskbarIcon"
        let customMain = loc "TabMenu.customMain"
        let originalMain = loc "TabMenu.originalMain"
        let customOnly = loc "TabMenu.customOnly"
        let websiteIcons = loc "TabMenu.websiteIcons"
        let imageAddress = loc "TabMenu.imageAddress"
        let imageExample = loc "TabMenu.imageExample"
        let wholeImage = loc "TabMenu.wholeImage"
        let cropImage = loc "TabMenu.cropImage"
        let cropHint = loc "TabMenu.cropHint"
        let imageHint = loc "TabMenu.imageHint"
        let webpUnsupported = loc "TabMenu.webpUnsupported"
        let svgUnsupported = loc "TabMenu.svgUnsupported"
        let imageUnavailable = loc "TabMenu.imageUnavailable"
        let getWebsiteIcon = loc "TabMenu.getWebsiteIcon"
        let fetchingIcon = loc "TabMenu.fetchingIcon"
        let invalidWebsite = loc "TabMenu.invalidWebsite"
        let websiteAuto = loc "TabMenu.websiteAuto"
        let websiteLight = loc "TabMenu.websiteLight"
        let websiteDark = loc "TabMenu.websiteDark"
        let websiteUnavailable = loc "TabMenu.websiteUnavailable"
        let iconSaveFailed = loc "TabMenu.iconSaveFailed"
        let chooseEmoji = loc "TabMenu.chooseEmoji"
        let searchEmoji = loc "TabMenu.searchEmoji"
        let emojiLoading = loc "TabMenu.emojiLoading"
        let emojiUnavailable = loc "TabMenu.emojiUnavailable"
        let emojiEmpty = loc "TabMenu.emojiEmpty"
        let emojiCategories = [|
            loc "TabMenu.emojiCategories.0"
            loc "TabMenu.emojiCategories.1"
            loc "TabMenu.emojiCategories.2"
            loc "TabMenu.emojiCategories.3"
            loc "TabMenu.emojiCategories.4"
            loc "TabMenu.emojiCategories.5"
            loc "TabMenu.emojiCategories.6"
            loc "TabMenu.emojiCategories.7"
        |]
        let emojiResults = loc "TabMenu.emojiResults"
        let emojiTones = [|
            loc "TabMenu.emojiTones.0"
            loc "TabMenu.emojiTones.1"
            loc "TabMenu.emojiTones.2"
            loc "TabMenu.emojiTones.3"
            loc "TabMenu.emojiTones.4"
            loc "TabMenu.emojiTones.5"
        |]
        let systemEmojiHint = loc "TabMenu.systemEmojiHint"
        let customIconInput = loc "TabMenu.customIconInput"
        let noIconChoices = loc "TabMenu.noIconChoices"
        let iconStar = loc "TabMenu.iconStar"
        let iconHeart = loc "TabMenu.iconHeart"
        let iconHome = loc "TabMenu.iconHome"
        let iconFolder = loc "TabMenu.iconFolder"
        let iconNote = loc "TabMenu.iconNote"
        let iconBook = loc "TabMenu.iconBook"
        let iconWork = loc "TabMenu.iconWork"
        let iconTools = loc "TabMenu.iconTools"
        let iconMusic = loc "TabMenu.iconMusic"
        let iconGame = loc "TabMenu.iconGame"
        let iconGlobe = loc "TabMenu.iconGlobe"
        let iconCoffee = loc "TabMenu.iconCoffee"
        let currentIcon = loc "TabMenu.currentIcon"
        let tabIcon = loc "TabMenu.tabIcon"
        let systemTabIcons = loc "TabMenu.systemTabIcons"
        let appTabIcons = loc "TabMenu.appTabIcons"
        let pastedImage = loc "TabMenu.pastedImage"
        let customImage = loc "TabMenu.customImage"
        let recentTabIcons = loc "TabMenu.recentTabIcons"
        let iconApplication = loc "TabMenu.iconApplication"
        let iconInformation = loc "TabMenu.iconInformation"
        let iconWarning = loc "TabMenu.iconWarning"
        let iconError = loc "TabMenu.iconError"
        let iconQuestion = loc "TabMenu.iconQuestion"
        let iconShield = loc "TabMenu.iconShield"
        let closeSelected = loc "TabMenu.closeSelected"
        let windowBehavior = loc "TabMenu.windowBehavior"
        let groupTopmost = loc "TabMenu.groupTopmost"
        let keepWindowSizes = loc "TabMenu.keepWindowSizes"
        let transparentMode = loc "TabMenu.transparentMode"
        let transparentModeNote = loc "TabMenu.transparentModeNote"
        /// Under the alignments: the tabs can also be dragged along their edge with the right button.
        let dragToPlace = loc "TabMenu.dragToPlace"
        /// For the position menu: drag to window edges to change which edge the tabs are on.
        let dragToChangePosition = loc "TabMenu.dragToChangePosition"
        /// In place of the hint once the row has been dragged, marked as the alignments are.
        let draggedPlace = loc "TabMenu.draggedPlace"
        let split = loc "TabMenu.split"
        /// A window chosen from a list goes on that side of the tab.
        let splitPickRight = loc "TabMenu.splitPickRight"
        let splitPickBelow = loc "TabMenu.splitPickBelow"
        let splitPickLeft = loc "TabMenu.splitPickLeft"
        let splitPickAbove = loc "TabMenu.splitPickAbove"
        let splitEmpty = loc "TabMenu.splitEmpty"
        let splitChoose = loc "TabMenu.splitChoose"
        let splitOr = loc "TabMenu.splitOr"
        let addTabHint multiline =
            let gap = if multiline then "\n" else " "
            { en="Left-click to open a new tab."+gap+"Right-click to add an existing window."
              zh="左键新建标签。"+(if multiline then gap else "")+"右键添加已有窗口。"
              zhHant="按左鍵開啟新分頁。"+(if multiline then gap else "")+"按右鍵加入現有視窗。";
              es="Haz clic izquierdo para abrir una nueva pestaña."+gap+"Haz clic derecho para añadir una ventana existente.";
              fr="Clic gauche pour ouvrir un nouvel onglet."+gap+"Clic droit pour ajouter une fenêtre existante.";
              de="Linksklick, um einen neuen Tab zu öffnen."+gap+"Rechtsklick, um ein vorhandenes Fenster hinzuzufügen.";
              pt="Clique com o botão esquerdo para abrir uma nova aba."+gap+"Clique com o botão direito para adicionar uma janela existente.";
              it="Fai clic sinistro per aprire una nuova scheda."+gap+"Fai clic destro per aggiungere una finestra esistente.";
              ru="Нажмите левой кнопкой, чтобы открыть новую вкладку."+gap+"Нажмите правой кнопкой, чтобы добавить существующее окно.";
              hi="नया टैब खोलने के लिए बायाँ क्लिक करें।"+gap+"मौजूदा विंडो जोड़ने के लिए दायाँ क्लिक करें।";
              id="Klik kiri untuk membuka tab baru."+gap+"Klik kanan untuk menambahkan jendela yang ada.";
              vi="Nhấp chuột trái để mở thẻ mới."+gap+"Nhấp chuột phải để thêm cửa sổ hiện có.";
              tr="Yeni bir sekme açmak için sol tıklayın."+gap+"Mevcut bir pencere eklemek için sağ tıklayın.";
              pl="Kliknij lewym przyciskiem, aby otworzyć nową kartę."+gap+"Kliknij prawym przyciskiem, aby dodać istniejące okno.";
              nl="Klik links om een nieuw tabblad te openen."+gap+"Klik rechts om een bestaand venster toe te voegen.";
              th="คลิกซ้ายเพื่อเปิดแท็บใหม่"+gap+"คลิกขวาเพื่อเพิ่มหน้าต่างที่มีอยู่";
              uk="Натисніть лівою кнопкою, щоб відкрити нову вкладку."+gap+"Натисніть правою кнопкою, щоб додати наявне вікно.";
              ja="左クリックで新しいタブを開きます。"+(if multiline then gap else "")+"右クリックで既存のウィンドウを追加します。"
              ar="انقر بزر الفأرة الأيسر لفتح علامة تبويب جديدة."+gap+"انقر بزر الفأرة الأيمن لإضافة نافذة موجودة."
              ko="왼쪽 클릭으로 새 탭을 엽니다."+gap+"오른쪽 클릭으로 기존 창을 추가합니다." } |> inlineLoc
        let click = loc "TabMenu.click"
        let pickAdd = loc "TabMenu.pickAdd"
        let pickToggle = loc "TabMenu.pickToggle"
        let pickMultiple = loc "TabMenu.pickMultiple"
        let pickRange = loc "TabMenu.pickRange"
        let closeWindows = loc "TabMenu.closeWindows"
        let addSelectedCount = loc "TabMenu.addSelectedCount"
        let createGroupCount = loc "TabMenu.createGroupCount"
        let addToWindowGroup = loc "TabMenu.addToWindowGroup"
        let closeSelectedCount = loc "TabMenu.closeSelectedCount"
        let selectionHidden = loc "TabMenu.selectionHidden"
        let pinnedProtected = loc "TabMenu.pinnedProtected"
        let confirmSelection = loc "TabMenu.confirmSelection"
        let addExisting = loc "TabMenu.addExisting"
        let splitSearch = loc "TabMenu.splitSearch"
        let splitShow = loc "TabMenu.splitShow"
        let splitNoWindows = loc "TabMenu.splitNoWindows"
        let splitMerge = loc "TabMenu.splitMerge"
        let splitMakeStacked = loc "TabMenu.splitMakeStacked"
        let splitMakeSideBySide = loc "TabMenu.splitMakeSideBySide"
        let splitSwap = loc "TabMenu.splitSwap"
        let splitEqual = loc "TabMenu.splitEqual"
        let splitRatio = loc "TabMenu.splitRatio"
        let splitFailed = loc "TabMenu.splitFailed"
        let top = loc "TabMenu.top"
        let bottom = loc "TabMenu.bottom"
        let showIconsOnly = loc "TabMenu.showIconsOnly"
        let newTab = loc "TabMenu.newTab"
        let renameTab = loc "TabMenu.renameTab"
        let restoreTabName = loc "TabMenu.restoreTabName"
        let pinTab = loc "TabMenu.pinTab"
        let unpinTab = loc "TabMenu.unpinTab"
        let stack = loc "TabMenu.stack"
        let stackDisplay = loc "TabMenu.stackDisplay"
        let selectedTabs = loc "TabMenu.selectedTabs"
        let moveSelected = loc "TabMenu.moveSelected"
        let stackByApp = loc "TabMenu.stackByApp"
        let stackThisApp = loc "TabMenu.stackThisApp"
        let stackSelected = loc "TabMenu.stackSelected"
        let addToStack = loc "TabMenu.addToStack"
        let removeFromStack = loc "TabMenu.removeFromStack"
        let addSelectedToStack = loc "TabMenu.addSelectedToStack"
        let removeSelectedFromStack = loc "TabMenu.removeSelectedFromStack"
        let mergeStacks = loc "TabMenu.mergeStacks"
        let unstack = loc "TabMenu.unstack"
        let sortTabs = loc "TabMenu.sortTabs"
        let combineTaskbarIcons = loc "TabMenu.combineTaskbarIcons"
        /// Shown greyed out under "Combine taskbar icons" while the group's windows keep their own buttons.
        let combineBlockedPermissions = loc "TabMenu.combineBlockedPermissions"
        let combineBlockedDesktop = loc "TabMenu.combineBlockedDesktop"
        let combineBlockedPlacement = loc "TabMenu.combineBlockedPlacement"
        /// For the group's own taskbar button, shown while its icons are combined.
        let chooseTabIconFile = loc "TabMenu.chooseTabIconFile"
        let changeTabIcon = loc "TabMenu.changeTabIcon"
        let restoreTabIcon = loc "TabMenu.restoreTabIcon"
        let invalidTabIcon = loc "TabMenu.invalidTabIcon"
        let changeTaskbarIcon = loc "TabMenu.changeTaskbarIcon"
        let restoreTaskbarIcon = loc "TabMenu.restoreTaskbarIcon"
        /// The kinds named with their extensions, so programs are seen to be taken too.
        let taskbarIconFiles = loc "TabMenu.taskbarIconFiles"
        let numberShortcut = loc "TabMenu.numberShortcut"
        let tabShortcuts = loc "TabMenu.tabShortcuts"
        let enableTabs = loc "TabMenu.enableTabs"
        let autoGroupWindows = loc "TabMenu.autoGroupWindows"
        let close = loc "TabMenu.close"
        let closeOthers = loc "TabMenu.closeOthers"
        let closeToRight = loc "TabMenu.closeToRight"
        let closeBelow = loc "TabMenu.closeBelow"
        let closeAllOf exe = { en=sprintf "Close all '%s' tabs" exe; zh=sprintf "关闭“%s”的所有标签" exe; zhHant=sprintf "關閉「%s」的所有分頁" exe;
                               es=sprintf "Cerrar todas las pestañas de %s" exe;
                               fr=sprintf "Fermer tous les onglets de %s" exe;
                               de=sprintf "Alle Tabs von %s schließen" exe;
                               pt=sprintf "Fechar todas as abas de %s" exe;
                               it=sprintf "Chiudi tutte le schede di %s" exe;
                               ru=sprintf "Закрыть все вкладки приложения «%s»" exe;
                               hi=sprintf "%s के सभी टैब बंद करें" exe;
                               id=sprintf "Tutup semua tab %s" exe;
                               vi=sprintf "Đóng tất cả các thẻ của %s" exe;
                               tr=sprintf "%s uygulamasının tüm sekmelerini kapat" exe;
                               pl=sprintf "Zamknij wszystkie karty aplikacji %s" exe;
                               nl=sprintf "Alle tabbladen van %s sluiten" exe;
                               th=sprintf "ปิดแท็บทั้งหมดของ %s" exe;
                               uk=sprintf "Закрити всі вкладки програми «%s»" exe;
                               ja=sprintf "「%s」のタブをすべて閉じる" exe; ar=sprintf "إغلاق جميع علامات تبويب «%s»" exe; ko=sprintf "‘%s’ 탭 모두 닫기" exe } |> inlineLoc
        let closeAll = loc "TabMenu.closeAll"
        let settings = loc "TabMenu.settings"

    /// Menu shown when a tab is dropped with the right mouse button.
    module DropMenu =
        let copy = loc "DropMenu.copy"
        let move = loc "DropMenu.move"
        /// Under the strip while files are dragged over an Explorer tab; %1 is the folder's name.
        let moveTo = loc "DropMenu.moveTo"
        let copyTo = loc "DropMenu.copyTo"

    /// The title bar drop setting.
    module TitleBarDrop =
        /// The setting's choices: always, only with a key held, or never.
        /// Short enough that the dropdown keeps the width of the others in Settings.
        let holdShift = loc "TitleBarDrop.holdShift"
        let holdCtrl = loc "TitleBarDrop.holdCtrl"
        let off = loc "TitleBarDrop.off"

    /// Settings window chrome and page titles.
    module SettingsWindow =
        let title = loc "SettingsWindow.title"
        let search = loc "SettingsWindow.search"
        let searchSettings = loc "SettingsWindow.searchSettings"
        let searchSuggestions = loc "SettingsWindow.searchSuggestions"
        /// Where a search result lives when it is on no page: the language picker.
        let sidebar = loc "SettingsWindow.sidebar"
        let searchResults = loc "SettingsWindow.searchResults"
        let noMatches = loc "SettingsWindow.noMatches"
        let followWindows = loc "SettingsWindow.followWindows"
        let howToUse = loc "SettingsWindow.howToUse"
        let pageScroll = loc "SettingsWindow.pageScroll"

    module Pages =
        let general = loc "Pages.general"
        let appearance = loc "Pages.appearance"
        let shortcuts = loc "Pages.shortcuts"
        let appRules = loc "Pages.appRules"
        let workspaces = loc "Pages.workspaces"
        let diagnostics = loc "Pages.diagnostics"
        let mouseGestures = loc "Pages.mouseGestures"
        let title page =
            match page with
            | GeneralSettings -> general
            | AppearanceSettings -> appearance
            | HotKeySettings -> shortcuts
            | MouseGestureSettings -> mouseGestures
            | ProgramSettings -> appRules
            | LayoutSettings -> workspaces
            | DiagnosticsSettings -> diagnostics

    /// Captions, descriptions and search keywords of SettingsCatalog entries.
    module Settings =
        let private colorWords = loc "Settings.colorWords"
        /// The tabs' text, found as such: the settings name it by what it colours.
        let private tabTextWords = loc "Settings.tabTextWords"
        let private sizeWords = loc "Settings.sizeWords"
        let private hotkeyWords = loc "Settings.hotkeyWords"
        let theme = { caption=loc "Settings.theme.caption"
                      description=loc "Settings.theme.description"
                      keywords=loc "Settings.theme.keywords" }
        let language = { caption=loc "Settings.language.caption"
                         description=loc "Settings.language.description"
                         keywords=loc "Settings.language.keywords" }
        let launchAtSignIn = { caption=loc "Settings.launchAtSignIn.caption"
                               description=loc "Settings.launchAtSignIn.description"
                               keywords=loc "Settings.launchAtSignIn.keywords" }
        let restoreSession = { caption=loc "Settings.restoreSession.caption"
                               // One line beside the choice, which says whether apps are started.
                               description=loc "Settings.restoreSession.description"
                               keywords=loc "Settings.restoreSession.keywords" }
        let enableTabsByDefault = { caption=loc "Settings.enableTabsByDefault.caption"
                                    description=loc "Settings.enableTabsByDefault.description"
                                    keywords=none }
        let dimInactiveGroups = { caption=loc "Settings.dimInactiveGroups.caption"
                                  description=loc "Settings.dimInactiveGroups.description"
                                  keywords=loc "Settings.dimInactiveGroups.keywords" }
        /// Said as what it does, in the page's own word for them, as its per-app command is; a
        /// search for mouse gestures finds it by its keywords.
        let mouseGestures = { caption=loc "Settings.mouseGestures.caption"
                              description=loc "Settings.mouseGestures.description"
                              keywords=loc "Settings.mouseGestures.keywords" }
        let gestureHint = { caption=loc "Settings.gestureHint.caption"
                            description=loc "Settings.gestureHint.description"
                            keywords=loc "Settings.gestureHint.keywords" }
        let gestureTrail = { caption=loc "Settings.gestureTrail.caption"
                             description=loc "Settings.gestureTrail.description"
                             keywords=loc "Settings.gestureTrail.keywords" }
        let screenEdge = { caption=loc "Settings.screenEdge.caption"
                           description=loc "Settings.screenEdge.description"
                           keywords=loc "Settings.screenEdge.keywords" }
        let hotCorners = { caption=loc "Settings.hotCorners.caption"
                           description=loc "Settings.hotCorners.description"
                           keywords=loc "Settings.hotCorners.keywords" }
        let freehandSimilarity = { caption=loc "Settings.freehandSimilarity.caption"
                                   description=loc "Settings.freehandSimilarity.description"
                                   keywords=loc "Settings.freehandSimilarity.keywords" }
        let hotCornerDelay = { caption=loc "Settings.hotCornerDelay.caption"
                               description=loc "Settings.hotCornerDelay.description"
                               keywords=loc "Settings.hotCornerDelay.keywords" }
        let pauseInFullScreen = { caption=loc "Settings.pauseInFullScreen.caption"
                                  description=loc "Settings.pauseInFullScreen.description"
                                  keywords=loc "Settings.pauseInFullScreen.keywords" }
        let keepStrip = loc "Settings.keepStrip"
        let hideFully = loc "Settings.hideFully"
        let followAutoHide = loc "Settings.followAutoHide"
        let autoHideStyle =
            { caption=loc "Settings.autoHideStyle.caption"
              description=loc "Settings.autoHideStyle.description"
              keywords=loc "Settings.autoHideStyle.keywords" }
        let hideSingleTab =
            { caption=loc "Settings.hideSingleTab.caption"
              description=loc "Settings.hideSingleTab.description"
              keywords=loc "Settings.hideSingleTab.keywords" }
        let autoHide = { caption=loc "Settings.autoHide.caption"
                         description=loc "Settings.autoHide.description"
                         keywords=loc "Settings.autoHide.keywords" }
        let titleBarDrop = { caption=loc "Settings.titleBarDrop.caption"
                             description=loc "Settings.titleBarDrop.description"
                             keywords=loc "Settings.titleBarDrop.keywords" }
        let groupBorderStyle = {
            caption=TabMenu.globalBorder
            description=loc "Settings.groupBorderStyle.description"
            keywords=loc "Settings.groupBorderStyle.keywords" }
        let borderIncludesTabs = {
            caption=loc "Settings.borderIncludesTabs.caption"
            description=loc "Settings.borderIncludesTabs.description"
            keywords=loc "Settings.borderIncludesTabs.keywords" }
        let activeGroupBorderOnly = {
            caption=loc "Settings.activeGroupBorderOnly.caption"
            description=loc "Settings.activeGroupBorderOnly.description"
            keywords=loc "Settings.activeGroupBorderOnly.keywords" }
        let unifiedTheme = loc "Settings.unifiedTheme"
        let unifiedCaption = loc "Settings.unifiedCaption"
        let unifiedBackground = {
            caption=loc "Settings.unifiedBackground.caption"
            description=none
            keywords=loc "Settings.unifiedBackground.keywords" }
        let standardBar = loc "Settings.standardBar"
        let unifiedBar = loc "Settings.unifiedBar"
        let tabStacking = {
            caption=loc "Settings.tabStacking"
            description=loc "Settings.tabStacking.description"
            keywords=TabMenu.stack }
        let stackDropdown = loc "Settings.stackDropdown"
        let stackAccordion = loc "Settings.stackAccordion"
        let tabBarMode = {
            caption=loc "Settings.tabBarMode.caption"
            description=loc "Settings.tabBarMode.description"
            keywords=loc "Settings.tabBarMode.keywords" }
        let showGroupBorders = {
            caption=loc "Settings.showGroupBorders.caption"
            description=loc "Settings.showGroupBorders.description"
            keywords=loc "Settings.showGroupBorders.keywords" }
        let iconsOnly = { caption=TabMenu.showIconsOnly
                          description=loc "Settings.iconsOnly.description"
                          keywords=loc "Settings.iconsOnly.keywords" }
        let showTabsOnSwitch = { caption=loc "Settings.showTabsOnSwitch.caption"
                                 description=loc "Settings.showTabsOnSwitch.description"
                                 keywords=loc "Settings.showTabsOnSwitch.keywords" }
        let tabPosition = { caption=loc "Settings.tabPosition.caption"
                            description=none
                            keywords=loc "Settings.tabPosition.keywords" }
        let tabColumnWidthHint = loc "Settings.tabColumnWidthHint"
        let tabColumnWidth = { caption=loc "Settings.tabColumnWidth.caption"
                               description=none
                               keywords=loc "Settings.tabColumnWidth.keywords" }
        let tabAlignment = { caption=loc "Settings.tabAlignment.caption"
                             description=loc "Settings.tabAlignment.description"
                             keywords=loc "Settings.tabAlignment.keywords" }
        let combineTaskbarIcons = { caption=loc "Settings.combineTaskbarIcons.caption"
                                    description=none
                                    keywords=loc "Settings.combineTaskbarIcons.keywords" }
        let replaceAltTab = { caption=loc "Settings.replaceAltTab.caption"
                              description=loc "Settings.replaceAltTab.description"
                              keywords=loc "Settings.replaceAltTab.keywords" }
        let switcherStyle = { caption=loc "Settings.switcherStyle.caption"
                              description=loc "Settings.switcherStyle.description"
                              keywords=loc "Settings.switcherStyle.keywords" }
        let wheelTabLayout = { caption=loc "Settings.wheelTabLayout.caption"
                               description=loc "Settings.wheelTabLayout.description"
                               keywords=loc "Settings.wheelTabLayout.keywords" }
        let translucentWheel = { caption=loc "Settings.translucentWheel.caption"
                                 description=loc "Settings.translucentWheel.description"
                                 keywords=loc "Settings.translucentWheel.keywords" }
        let switcherShortcuts = { caption=loc "Settings.switcherShortcuts.caption"
                                  description=loc "Settings.switcherShortcuts.description"
                                  keywords=loc "Settings.switcherShortcuts.keywords" }
        let groupWindowsInSwitcher = { caption=loc "Settings.groupWindowsInSwitcher.caption"
                                       description=loc "Settings.groupWindowsInSwitcher.description"
                                       keywords=loc "Settings.groupWindowsInSwitcher.keywords" }
        let nextTab = { caption=loc "Settings.nextTab.caption"
                        description=loc "Settings.nextTab.description"
                        keywords=hotkeyWords }
        let previousTab = { caption=loc "Settings.previousTab.caption"
                            description=loc "Settings.previousTab.description"
                            keywords=hotkeyWords }
        let lastUsedTab = { caption=loc "Settings.lastUsedTab.caption"
                            description=loc "Settings.lastUsedTab.description"
                            keywords=loc "Settings.lastUsedTab.keywords" }
        let searchTabs = { caption=loc "Settings.searchTabs.caption"
                           description=loc "Settings.searchTabs.description"
                           keywords=loc "Settings.searchTabs.keywords" }
        let switchGroups = { caption=loc "Settings.switchGroups.caption"
                             description=loc "Settings.switchGroups.description"
                             keywords=loc "Settings.switchGroups.keywords" }
        /// Keys inside the palette and the window search only, beside the arrows.
        let listNext = { caption=loc "Settings.listNext.caption"
                         description=loc "Settings.listNext.description"
                         keywords=loc "Settings.listNext.keywords" }
        let listPrevious = { caption=loc "Settings.listPrevious.caption"
                             description=loc "Settings.listPrevious.description"
                             keywords=loc "Settings.listPrevious.keywords" }
        let commandPalette = { caption=loc "Settings.commandPalette.caption"
                               description=loc "Settings.commandPalette.description"
                               keywords=loc "Settings.commandPalette.keywords" }
        let newTab = { caption=loc "Settings.newTab.caption"
                       description=loc "Settings.newTab.description"
                       keywords=loc "Settings.newTab.keywords" }
        let closeTab = { caption=loc "Settings.closeTab.caption"
                         description=loc "Settings.closeTab.description"
                         keywords=loc "Settings.closeTab.keywords" }
        let private workspaceWords = loc "Settings.workspaceWords"
        let saveWorkspace = { caption=loc "Settings.saveWorkspace.caption"
                              description=loc "Settings.saveWorkspace.description"
                              keywords=workspaceWords }
        let restoreWorkspace = { caption=loc "Settings.restoreWorkspace.caption"
                                 description=loc "Settings.restoreWorkspace.description"
                                 keywords=workspaceWords }
        let private splitWords = loc "Settings.splitWords"
        let editGroups = { caption=loc "Settings.editGroups.caption"
                           description=loc "Settings.editGroups.description"
                           keywords=loc "Settings.editGroups.keywords" }
        let splitPickRight = { caption=loc "Settings.splitPickRight.caption"
                               description=loc "Settings.splitPickRight.description"
                               keywords=splitWords }
        let splitPickBelow = { caption=loc "Settings.splitPickBelow.caption"
                               description=loc "Settings.splitPickBelow.description"
                               keywords=splitWords }
        let splitPickLeft = { caption=loc "Settings.splitPickLeft.caption"
                              description=loc "Settings.splitPickLeft.description"
                              keywords=splitWords }
        let splitPickAbove = { caption=loc "Settings.splitPickAbove.caption"
                               description=loc "Settings.splitPickAbove.description"
                               keywords=splitWords }
        let splitFocusLeft = { caption=loc "Settings.splitFocusLeft.caption"
                               description=loc "Settings.splitFocusLeft.description"
                               keywords=splitWords }
        let splitFocusRight = { caption=loc "Settings.splitFocusRight.caption"
                                description=loc "Settings.splitFocusRight.description"
                                keywords=splitWords }
        let splitFocusUp = { caption=loc "Settings.splitFocusUp.caption"
                             description=loc "Settings.splitFocusUp.description"
                             keywords=splitWords }
        let splitFocusDown = { caption=loc "Settings.splitFocusDown.caption"
                               description=loc "Settings.splitFocusDown.description"
                               keywords=splitWords }
        let switchTabsByNumber = { caption=TabMenu.numberShortcut
                                   description=loc "Settings.switchTabsByNumber.description"
                                   keywords=loc "Settings.switchTabsByNumber.keywords" }
        let numberShortcut = { caption=loc "Settings.numberShortcut.caption"
                               description=none
                               keywords=loc "Settings.numberShortcut.keywords" }
        let enableNumberLeader = { caption=loc "Settings.enableNumberLeader.caption"; description=loc "Settings.enableNumberLeader.description"; keywords=none }
        let leaderKeys = { caption=loc "Settings.leaderKeys.caption"; description=loc "Settings.leaderKeys.description"; keywords=loc "Settings.leaderKeys.keywords" }
        let leaderKeyPresets = [| loc "Settings.leaderKeyPresets.0"; loc "Settings.leaderKeyPresets.1"; loc "Settings.leaderKeyPresets.2" |]
        let invalidLeaderKeys = loc "Settings.invalidLeaderKeys"
        let numberLeader = { caption=loc "Settings.numberLeader.caption"; description=none; keywords=none }
        let tabColors = loc "Settings.tabColors"
        let customTabColor = loc "Settings.customTabColor"
        let clearTabColor = loc "Settings.clearTabColor"
        let rememberTabColor = loc "Settings.rememberTabColor"
        let rememberTitleColor = loc "Settings.rememberTitleColor"
        let rememberTitlePartColor = loc "Settings.rememberTitlePartColor"
        /// The ellipsis in each language marks the place for the saved part of the title.
        let titlePartColorLabel (part:string option) =
            match part with
            | None -> rememberTitlePartColor
            | Some value ->
                let text = value.Replace("\t"," ").Replace("\r"," ").Replace("\n"," ")
                let elements = System.Globalization.StringInfo(text)
                let short = if elements.LengthInTextElements>28 then elements.SubstringByTextElements(0,27)+"…" else text
                LocalizedText.dynamic (fun code ->
                    let quoted =
                        match code with
                        | "zh" | "th" -> "“"+short+"”"
                        | "zh-Hant" | "ja" -> "「"+short+"」"
                        | "de" | "pl" -> "„"+short+"“"
                        | "fr" -> "« "+short+" »"
                        | "ru" | "uk" | "es" -> "«"+short+"»"
                        | _ -> "“"+short+"”"
                    let label = rememberTitlePartColor.forLanguage code
                    let gap = if label.EndsWith("…") && code<>"th" then " " else ""
                    label.Replace("…",gap+quoted))
        let titleContains = loc "Settings.titleContains"
        let titlePartHint = loc "Settings.titlePartHint"
        let titlePartNoMatch = loc "Settings.titlePartNoMatch"
        let manageTitleColors = loc "Settings.manageTitleColors"
        let savedTitleColors = loc "Settings.savedTitleColors"
        let addTitleColor = loc "Settings.addTitleColor"
        let titleColorText = loc "Settings.titleColorText"
        let titleColorDuplicate = loc "Settings.titleColorDuplicate"
        let titleColorChanged = loc "Settings.titleColorChanged"
        let titleCondition = loc "Settings.titleCondition"
        let noTitleColors = loc "Settings.noTitleColors"
        /// The condition includes its subject so the match cannot be mistaken for an app filter.
        let titleColorCondition kind (pattern:string) =
            LocalizedText.dynamic (fun code ->
                let choose exact starts ends contains regex =
                    match kind with
                    | 0 -> exact | 1 -> starts | 2 -> ends | 3 -> contains | _ -> regex
                let format =
                    match code with
                    | "zh" -> choose "标题等于「{0}」" "标题以「{0}」开头" "标题以「{0}」结尾" "标题包含「{0}」" "标题匹配正则表达式「{0}」"
                    | "zh-Hant" -> choose "標題等於「{0}」" "標題以「{0}」開頭" "標題以「{0}」結尾" "標題包含「{0}」" "標題符合規則運算式「{0}」"
                    | "ja" -> choose "タイトルが「{0}」と一致" "タイトルが「{0}」で始まる" "タイトルが「{0}」で終わる" "タイトルに「{0}」を含む" "タイトルが正規表現「{0}」に一致"
                    | "ko" -> choose "제목이 ‘{0}’와 일치" "제목이 ‘{0}’로 시작" "제목이 ‘{0}’로 끝남" "제목에 ‘{0}’ 포함" "제목이 정규식 ‘{0}’와 일치"
                    | "ar" -> choose "العنوان يساوي «{0}»" "العنوان يبدأ بـ «{0}»" "العنوان ينتهي بـ «{0}»" "العنوان يحتوي على «{0}»" "العنوان يطابق التعبير النمطي «{0}»"
                    | "de" -> choose "Titel ist „{0}“" "Titel beginnt mit „{0}“" "Titel endet mit „{0}“" "Titel enthält „{0}“" "Titel entspricht dem regulären Ausdruck „{0}“"
                    | "es" -> choose "El título es «{0}»" "El título empieza por «{0}»" "El título termina en «{0}»" "El título contiene «{0}»" "El título coincide con la expresión regular «{0}»"
                    | "fr" -> choose "Le titre est « {0} »" "Le titre commence par « {0} »" "Le titre finit par « {0} »" "Le titre contient « {0} »" "Le titre correspond à l’expression régulière « {0} »"
                    | "it" -> choose "Il titolo è «{0}»" "Il titolo inizia con «{0}»" "Il titolo finisce con «{0}»" "Il titolo contiene «{0}»" "Il titolo corrisponde all’espressione regolare «{0}»"
                    | "nl" -> choose "Titel is ‘{0}’" "Titel begint met ‘{0}’" "Titel eindigt op ‘{0}’" "Titel bevat ‘{0}’" "Titel komt overeen met de reguliere expressie ‘{0}’"
                    | "pl" -> choose "Tytuł to „{0}”" "Tytuł zaczyna się od „{0}”" "Tytuł kończy się na „{0}”" "Tytuł zawiera „{0}”" "Tytuł pasuje do wyrażenia regularnego „{0}”"
                    | "pt-BR" -> choose "O título é “{0}”" "O título começa com “{0}”" "O título termina com “{0}”" "O título contém “{0}”" "O título corresponde à expressão regular “{0}”"
                    | "ru" -> choose "Заголовок равен «{0}»" "Заголовок начинается с «{0}»" "Заголовок заканчивается на «{0}»" "Заголовок содержит «{0}»" "Заголовок соответствует регулярному выражению «{0}»"
                    | "uk" -> choose "Заголовок дорівнює «{0}»" "Заголовок починається з «{0}»" "Заголовок закінчується на «{0}»" "Заголовок містить «{0}»" "Заголовок відповідає регулярному виразу «{0}»"
                    | "tr" -> choose "Başlık “{0}” ile aynı" "Başlık “{0}” ile başlar" "Başlık “{0}” ile biter" "Başlık “{0}” içerir" "Başlık “{0}” normal ifadesiyle eşleşir"
                    | "vi" -> choose "Tiêu đề là “{0}”" "Tiêu đề bắt đầu bằng “{0}”" "Tiêu đề kết thúc bằng “{0}”" "Tiêu đề chứa “{0}”" "Tiêu đề khớp với biểu thức chính quy “{0}”"
                    | "id" -> choose "Judul sama dengan “{0}”" "Judul diawali “{0}”" "Judul diakhiri “{0}”" "Judul memuat “{0}”" "Judul cocok dengan ekspresi reguler “{0}”"
                    | "hi" -> choose "शीर्षक “{0}” है" "शीर्षक “{0}” से शुरू होता है" "शीर्षक “{0}” पर समाप्त होता है" "शीर्षक में “{0}” है" "शीर्षक रेगुलर एक्सप्रेशन “{0}” से मेल खाता है"
                    | "th" -> choose "ชื่อหน้าต่างตรงกับ “{0}”" "ชื่อหน้าต่างขึ้นต้นด้วย “{0}”" "ชื่อหน้าต่างลงท้ายด้วย “{0}”" "ชื่อหน้าต่างมี “{0}”" "ชื่อหน้าต่างตรงกับนิพจน์ทั่วไป “{0}”"
                    | _ -> choose "Title equals “{0}”" "Title starts with “{0}”" "Title ends with “{0}”" "Title contains “{0}”" "Title matches regex “{0}”"
                System.String.Format(format,pattern))
        let rememberGroupColor = loc "Settings.rememberGroupColor"
        let tabColorNames = [|
            loc "Settings.tabColorNames.0"; loc "Settings.tabColorNames.1"
            loc "Settings.tabColorNames.2"; loc "Settings.tabColorNames.3"
            loc "Settings.tabColorNames.4"; loc "Settings.tabColorNames.5"
            loc "Settings.tabColorNames.6"; loc "Settings.tabColorNames.7"
            loc "Settings.tabColorNames.8"; loc "Settings.tabColorNames.9"
            loc "Settings.tabColorNames.10"; loc "Settings.tabColorNames.11"
            loc "Settings.tabColorNames.12"; loc "Settings.tabColorNames.13"
            loc "Settings.tabColorNames.14"; loc "Settings.tabColorNames.15"
            loc "Settings.tabColorNames.16"
            loc "Settings.tabColorNames.17" |]
        /// The sample text on each swatch in the tab colour menu, as a tab would show it.
        let tabColorSample = loc "Settings.tabColorSample"
        let tabColorMode = { caption=loc "Settings.tabColorMode.caption"
                             description=loc "Settings.tabColorMode.description"
                             keywords=loc "Settings.tabColorMode.keywords" }
        let colorsOff = loc "Settings.colorsOff"
        let byWindow = loc "Settings.byWindow"
        let byApp = loc "Settings.byApp"
        let tabColorMenuHint = loc "Settings.tabColorMenuHint"
        let tabColorStyle = { caption=loc "Settings.tabColorStyle.caption"
                              description=none
                              keywords=loc "Settings.tabColorStyle.keywords" }
        let oldTabColorPreset = loc "Settings.tabColorPreset.caption"
        let tabColorPreset =
            let keywords = loc "Settings.tabColorPreset.keywords"
            { caption=loc "Themes.title"
              description=none
              keywords=LocalizedText.dynamic (fun code -> oldTabColorPreset.forLanguage code+" "+keywords.forLanguage code) }
        let stripe =loc "Settings.stripe"
        let fill = loc "Settings.fill"
        let numberShortcutMenuHint = loc "Settings.numberShortcutMenuHint"
        let tabShortcutsHint = loc "Settings.tabShortcutsHint"
        let numberShortcutFor name = { en=sprintf "Switch tabs by number in %s" name; zh=sprintf "在 %s 中按数字切换标签" name; zhHant=sprintf "在「%s」中依編號切換分頁" name;
                                       es=sprintf "Cambiar de pestaña por número en %s" name;
                                       fr=sprintf "Changer d’onglet par numéro dans %s" name;
                                       de=sprintf "In %s Tabs per Nummer wechseln" name;
                                       pt=sprintf "Alternar abas pelo número em %s" name;
                                       it=sprintf "Passa alle schede per numero in %s" name;
                                       ru=sprintf "Переключать вкладки по номеру в «%s»" name;
                                       hi=sprintf "%s में नंबर से टैब बदलें" name;
                                       id=sprintf "Beralih tab berdasarkan nomor di %s" name;
                                       vi=sprintf "Chuyển thẻ theo số trong %s" name;
                                       tr=sprintf "%s uygulamasında sekmeleri numarayla değiştir" name;
                                       pl=sprintf "Przełączaj karty według numeru w aplikacji %s" name;
                                       nl=sprintf "Tabbladen op nummer kiezen in %s" name;
                                       th=sprintf "สลับแท็บตามหมายเลขใน %s" name;
                                       uk=sprintf "Перемикати вкладки за номером у «%s»" name;
                                       ja=sprintf "%s のタブを番号で切り替え" name; ar=sprintf "التبديل بين علامات التبويب بالأرقام في %s" name; ko=sprintf "%s에서 번호로 탭 전환" name } |> inlineLoc
        /// The choices of Switch tabs by number: off, or the key held with 1–9.
        let numberShortcutOff = loc "Settings.numberShortcutOff"
        let numberShortcutWith key = { en=sprintf "%s + 1–9" key; zh=sprintf "%s + 1–9" key; zhHant=sprintf "%s + 1–9" key;
                                       es=sprintf "%s + 1–9" key;
                                       fr=sprintf "%s + 1–9" key;
                                       de=sprintf "%s + 1–9" key;
                                       pt=sprintf "%s + 1–9" key;
                                       it=sprintf "%s + 1–9" key;
                                       ru=sprintf "%s + 1–9" key;
                                       hi=sprintf "%s + 1–9" key;
                                       id=sprintf "%s + 1–9" key;
                                       vi=sprintf "%s + 1–9" key;
                                       tr=sprintf "%s + 1–9" key;
                                       pl=sprintf "%s + 1–9" key;
                                       nl=sprintf "%s + 1–9" key;
                                       th=sprintf "%s + 1–9" key;
                                       uk=sprintf "%s + 1–9" key;
                                       ja=sprintf "%s + 1～9" key; ar=sprintf "%s + 1–9" key; ko=sprintf "%s + 1–9" key } |> inlineLoc
        let numberShortcutCtrl = loc "Settings.numberShortcutCtrl"
        let numberShortcutAlt = loc "Settings.numberShortcutAlt"
        let activateOnHover = { caption=loc "Settings.activateOnHover.caption"
                                description=loc "Settings.activateOnHover.description"
                                keywords=loc "Settings.activateOnHover.keywords" }
        let tabHoverPreview = { caption=loc "Settings.tabHoverPreview.caption"
                                description=loc "Settings.tabHoverPreview.description"
                                keywords=loc "Settings.tabHoverPreview.keywords" }
        let shiftScroll = { caption=loc "Settings.shiftScroll.caption"
                            description=loc "Settings.shiftScroll.description"
                            keywords=loc "Settings.shiftScroll.keywords" }
        let ctrlScroll = { caption=loc "Settings.ctrlScroll.caption"
                           description=loc "Settings.ctrlScroll.description"
                           keywords=loc "Settings.ctrlScroll.keywords" }
        let middleClickClose = { caption=loc "Settings.middleClickClose.caption"
                                 description=loc "Settings.middleClickClose.description"
                                 keywords=loc "Settings.middleClickClose.keywords" }
        let tabTextColor = { caption=loc "Settings.tabTextColor.caption"; description=none; keywords=tabTextWords }
        let tabOpacity = { caption=loc "Settings.tabOpacity.caption"
                           description=loc "Settings.tabOpacity.description"
                           keywords=loc "Settings.tabOpacity.keywords" }
        let indicatorStyles = [
            loc "Settings.indicatorStyles.0"
            loc "Settings.indicatorStyles.1"
            loc "Settings.indicatorStyles.2"
            loc "Settings.indicatorStyles.3"
            loc "Settings.indicatorStyles.4" ]
        let activeTabIndicator =
            let aliases =
                [loc "Settings.activeTabIndicator.keywords";loc "Themes.underline";loc "Themes.minimalOutline"] @ indicatorStyles
            { caption=loc "Settings.activeTabIndicator.caption"
              description=loc "Settings.activeTabIndicator.description"
              keywords=LocalizedText.dynamic (fun code -> aliases |> List.map(fun text -> text.forLanguage code) |> String.concat " ") }
        let tabTextBold = { caption=loc "Settings.tabTextBold.caption"
                            description=loc "Settings.tabTextBold.description"
                            keywords=tabTextWords }
        let tabAddButton = { caption=loc "Settings.tabAddButton.caption"
                             description=TabMenu.addTabHint false
                             keywords=loc "Settings.tabAddButton.keywords" }
        let addButtonHover = loc "Settings.addButtonHover"
        let tabCloseButton = { caption=loc "Settings.tabCloseButton.caption"
                               description=loc "Settings.tabCloseButton.description"
                               keywords=loc "Settings.tabCloseButton.keywords" }
        let closeOnActiveAndHover = loc "Settings.closeOnActiveAndHover"
        let closeOnActive = loc "Settings.closeOnActive"
        let boldAllTabs = loc "Settings.boldAllTabs"
        let tabNormalBgColor = { caption=loc "Settings.tabNormalBgColor.caption"; description=none; keywords=colorWords }
        let tabActiveBgColor = { caption=loc "Settings.tabActiveBgColor.caption"; description=none; keywords=colorWords }
        let tabHighlightBgColor = { caption=loc "Settings.tabHighlightBgColor.caption"; description=none; keywords=colorWords }
        let tabFlashBgColor = { caption=loc "Settings.tabFlashBgColor.caption"
                                description=loc "Settings.tabFlashBgColor.description"
                                keywords=loc "Settings.tabFlashBgColor.keywords" }
        let tabStyle = { caption=loc "Settings.tabStyle.caption"
                         description=loc "Settings.tabStyle.description"
                         keywords=loc "Settings.tabStyle.keywords" }
        let tabHeightHint = loc "Settings.tabHeightHint"
        let tabHeight = { caption=loc "Settings.tabHeight.caption"; description=none; keywords=sizeWords }
        let tabMaxWidth = { caption=loc "Settings.tabMaxWidth.caption"; description=none; keywords=sizeWords }
        let tabOverlap = { caption=loc "Settings.tabOverlap.caption"
                           description=none
                           keywords=loc "Settings.tabOverlap.keywords" }
        let tabIndent = { caption=loc "Settings.tabIndent.caption"
                          description=loc "Settings.tabIndent.description"
                          keywords=loc "Settings.tabIndent.keywords" }
        let appRules = { caption=Pages.appRules
                         description=loc "Settings.appRules.description"
                         keywords=loc "Settings.appRules.keywords" }
        let workspaces = { caption=Pages.workspaces
                           description=loc "Settings.workspaces.description"
                           keywords=loc "Settings.workspaces.keywords" }
        let diagnostics = { caption=Pages.diagnostics
                            description=loc "Settings.diagnostics.description"
                            keywords=loc "Settings.diagnostics.keywords" }
        let recordResources = { caption=loc "Settings.recordResources.caption"
                                description=loc "Settings.recordResources.description"
                                keywords=loc "Settings.recordResources.keywords" }
        let settingsLocation = { caption=loc "Settings.settingsLocation.caption"
                                 description=none
                                 keywords=loc "Settings.settingsLocation.keywords" }
        let settingsBackup = { caption=loc "Settings.settingsBackup.caption"
                               description=loc "Settings.settingsBackup.description"
                               keywords=loc "Settings.settingsBackup.keywords" }
        let settingsReset = { caption=loc "Settings.settingsReset.caption"
                              description=loc "Settings.settingsReset.description"
                              keywords=loc "Settings.settingsReset.keywords" }

    /// What letting go of a dragged tab here would do, on the preview.
    /// Notices: a bold title naming what is restored or saved (the last session, or a workspace
    /// by its name), and below it what is happening to it.
    let private arabicCount singular dual plural count =
        match count with
        | 1 -> singular + " واحدة"
        | 2 -> dual
        | n when n % 100 >= 3 && n % 100 <= 10 -> sprintf "%d %s" n plural
        | n -> sprintf "%d %s" n singular

    let private arabicWindows = arabicCount "نافذة" "نافذتان" "نوافذ"
    let private arabicGroups = arabicCount "مجموعة" "مجموعتان" "مجموعات"

    module Notices =
        let lastSession = loc "Notices.lastSession"
        let restoring = loc "Notices.restoring"
        let launching count =
            { en=(if count=1 then "Starting an app…" else sprintf "Starting %d apps…" count)
              zh=sprintf "正在启动 %d 个应用…" count
              zhHant=sprintf "正在啟動 %d 個應用程式…" count;
              es=(if count=1 then "Iniciando una aplicación…" else sprintf "Iniciando %d aplicaciones…" count);
              fr=(if count=1 then "Lancement d’une application…" else sprintf "Lancement de %d applications…" count);
              de=(if count=1 then "App wird gestartet…" else sprintf "%d Apps werden gestartet…" count);
              pt=(if count=1 then "Iniciando um aplicativo…" else sprintf "Iniciando %d aplicativos…" count);
              it=(if count=1 then "Avvio dell’app…" else sprintf "Avvio di %d app…" count);
              ru=(if count=1 then "Запуск приложения…" else sprintf "Запуск приложений (%d)…" count);
              hi=(if count=1 then "ऐप शुरू हो रहा है…" else sprintf "%d ऐप शुरू हो रहे हैं…" count);
              id=(if count=1 then "Menjalankan aplikasi…" else sprintf "Menjalankan %d aplikasi…" count);
              vi=(if count=1 then "Đang mở ứng dụng…" else sprintf "Đang mở %d ứng dụng…" count);
              tr=(if count=1 then "Uygulama başlatılıyor…" else sprintf "%d uygulama başlatılıyor…" count);
              pl=(if count=1 then "Uruchamianie aplikacji…" else sprintf "Uruchamianie aplikacji (%d)…" count);
              nl=(if count=1 then "App wordt gestart…" else sprintf "%d apps worden gestart…" count);
              th=(if count=1 then "กำลังเปิดแอป…" else sprintf "กำลังเปิดแอป %d แอป…" count);
              uk=(if count=1 then "Запуск програми…" else sprintf "Запуск програм (%d)…" count);
              ja=sprintf "アプリを %d 個起動しています…" count
              ar=(if count=1 then "جارٍ تشغيل تطبيق…" else sprintf "جارٍ تشغيل التطبيقات (%d)…" count)
              ko=sprintf "앱 %d개를 시작하는 중…" count } |> inlineLoc
        let restored restored missing =
            { en=(if restored=1 then "Restored 1 window" else sprintf "Restored %d windows" restored)+(if missing=0 then "" else sprintf ", %d not found" missing)
              zh=(sprintf "已恢复 %d 个窗口" restored)+(if missing=0 then "" else sprintf "，%d 个未找到" missing)
              zhHant=(sprintf "已還原 %d 個視窗" restored)+(if missing=0 then "" else sprintf "，%d 個找不到" missing);
              es=(if restored=1 then "Se restauró 1 ventana" else sprintf "Se restauraron %d ventanas" restored)+(if missing=0 then "" elif missing=1 then ", 1 no encontrada" else sprintf ", %d no encontradas" missing);
              fr=(if restored=0 then "Aucune fenêtre restaurée" elif restored=1 then "1 fenêtre restaurée" else sprintf "%d fenêtres restaurées" restored)+(if missing=0 then "" elif missing=1 then ", 1 introuvable" else sprintf ", %d introuvables" missing);
              de=(if restored=1 then "1 Fenster wiederhergestellt" else sprintf "%d Fenster wiederhergestellt" restored)+(if missing=0 then "" else sprintf ", %d nicht gefunden" missing);
              pt=(if restored=1 then "1 janela restaurada" else sprintf "%d janelas restauradas" restored)+(if missing=0 then "" elif missing=1 then ", 1 não encontrada" else sprintf ", %d não encontradas" missing);
              it=(if restored=1 then "1 finestra ripristinata" else sprintf "%d finestre ripristinate" restored)+(if missing=0 then "" elif missing=1 then ", 1 non trovata" else sprintf ", %d non trovate" missing);
              ru=(if restored=1 then "Восстановлено 1 окно" else sprintf "Восстановлено окон: %d" restored)+(if missing=0 then "" else sprintf ", не найдено: %d" missing);
              hi=(if restored=1 then "1 विंडो बहाल की गई" else sprintf "%d विंडो बहाल की गईं" restored)+(if missing=0 then "" elif missing=1 then ", 1 नहीं मिली" else sprintf ", %d नहीं मिलीं" missing);
              id=(sprintf "%d jendela dipulihkan" restored)+(if missing=0 then "" else sprintf ", %d tidak ditemukan" missing);
              vi=(sprintf "Đã khôi phục %d cửa sổ" restored)+(if missing=0 then "" else sprintf ", không tìm thấy %d" missing);
              tr=(sprintf "%d pencere geri yüklendi" restored)+(if missing=0 then "" else sprintf ", %d bulunamadı" missing);
              pl=(if restored=1 then "Przywrócono 1 okno" else sprintf "Przywrócono okien: %d" restored)+(if missing=0 then "" else sprintf ", nie znaleziono: %d" missing);
              nl=(if restored=1 then "1 venster hersteld" else sprintf "%d vensters hersteld" restored)+(if missing=0 then "" else sprintf ", %d niet gevonden" missing);
              th=(sprintf "คืนค่า %d หน้าต่างแล้ว" restored)+(if missing=0 then "" else sprintf ", ไม่พบ %d" missing);
              uk=(if restored=1 then "Відновлено 1 вікно" else sprintf "Відновлено вікон: %d" restored)+(if missing=0 then "" else sprintf ", не знайдено: %d" missing);
              ja=(sprintf "%d 個のウィンドウを復元しました" restored)+(if missing=0 then "" else sprintf "（%d 個は見つかりません）" missing)
              ar=(if restored=0 then "لم تُستعد أي نافذة" else "استُعيدت " + arabicWindows restored) + (if missing=0 then "" else sprintf "، عدد النوافذ التي لم يُعثر عليها: %d" missing)
              ko=(sprintf "창 %d개를 복원했습니다" restored)+(if missing=0 then "" else sprintf "(%d개는 찾지 못함)" missing) } |> inlineLoc
        /// An error notice, with the reason the system gave.
        let restoreFailed reason =
            { en=sprintf "Could not restore. %s" reason; zh=sprintf "恢复失败。%s" reason; zhHant=sprintf "還原失敗。%s" reason;
              es=sprintf "No se pudo restaurar. %s" reason;
              fr=sprintf "Impossible de restaurer. %s" reason;
              de=sprintf "Wiederherstellung fehlgeschlagen. %s" reason;
              pt=sprintf "Não foi possível restaurar. %s" reason;
              it=sprintf "Impossibile ripristinare. %s" reason;
              ru=sprintf "Не удалось восстановить. %s" reason;
              hi=sprintf "बहाल नहीं किया जा सका। %s" reason;
              id=sprintf "Tidak dapat memulihkan. %s" reason;
              vi=sprintf "Không thể khôi phục. %s" reason;
              tr=sprintf "Geri yüklenemedi. %s" reason;
              pl=sprintf "Nie udało się przywrócić. %s" reason;
              nl=sprintf "Kan niet herstellen. %s" reason;
              th=sprintf "ไม่สามารถคืนค่าได้ %s" reason;
              uk=sprintf "Не вдалося відновити. %s" reason;
              ja=sprintf "復元できませんでした。%s" reason; ar=sprintf "تعذّرت الاستعادة. %s" reason; ko=sprintf "복원하지 못했습니다. %s" reason } |> inlineLoc
        let saveFailed reason =
            { en=sprintf "Could not save. %s" reason; zh=sprintf "保存失败。%s" reason; zhHant=sprintf "儲存失敗。%s" reason;
              es=sprintf "No se pudo guardar. %s" reason;
              fr=sprintf "Impossible d’enregistrer. %s" reason;
              de=sprintf "Speichern fehlgeschlagen. %s" reason;
              pt=sprintf "Não foi possível salvar. %s" reason;
              it=sprintf "Impossibile salvare. %s" reason;
              ru=sprintf "Не удалось сохранить. %s" reason;
              hi=sprintf "सहेजा नहीं जा सका। %s" reason;
              id=sprintf "Tidak dapat menyimpan. %s" reason;
              vi=sprintf "Không thể lưu. %s" reason;
              tr=sprintf "Kaydedilemedi. %s" reason;
              pl=sprintf "Nie udało się zapisać. %s" reason;
              nl=sprintf "Kan niet opslaan. %s" reason;
              th=sprintf "บันทึกไม่สำเร็จ %s" reason;
              uk=sprintf "Не вдалося зберегти. %s" reason;
              ja=sprintf "保存できませんでした。%s" reason; ar=sprintf "تعذّر الحفظ. %s" reason; ko=sprintf "저장하지 못했습니다. %s" reason } |> inlineLoc
        let saved windows =
            { en=(if windows=1 then "Saved with 1 window" else sprintf "Saved with %d windows" windows)
              zh=sprintf "已保存，共 %d 个窗口" windows
              zhHant=sprintf "已儲存，共 %d 個視窗" windows;
              es=(if windows=1 then "Guardado con 1 ventana" else sprintf "Guardado con %d ventanas" windows);
              fr=(if windows<=1 then sprintf "Enregistré avec %d fenêtre" windows else sprintf "Enregistré avec %d fenêtres" windows);
              de=(if windows=1 then "Mit 1 Fenster gespeichert" else sprintf "Mit %d Fenstern gespeichert" windows);
              pt=(if windows=1 then "Salvo com 1 janela" else sprintf "Salvo com %d janelas" windows);
              it=(if windows=1 then "Salvataggio completato (1 finestra)" else sprintf "Salvataggio completato (%d finestre)" windows);
              ru=(if windows=1 then "Сохранено (1 окно)" else sprintf "Сохранено (окон: %d)" windows);
              hi=(sprintf "%d विंडो के साथ सहेजा गया" windows);
              id=(sprintf "Disimpan dengan %d jendela" windows);
              vi=(sprintf "Đã lưu cùng %d cửa sổ" windows);
              tr=(sprintf "%d pencere ile kaydedildi" windows);
              pl=(if windows=1 then "Zapisano (1 okno)" else sprintf "Zapisano (okna: %d)" windows);
              nl=(if windows=1 then "Opgeslagen met 1 venster" else sprintf "Opgeslagen met %d vensters" windows);
              th=(sprintf "บันทึกพร้อม %d หน้าต่างแล้ว" windows);
              uk=(if windows=1 then "Збережено (1 вікно)" else sprintf "Збережено (вікон: %d)" windows);
              ja=sprintf "保存しました（ウィンドウ %d 個）" windows
              ar=sprintf "تم الحفظ (عدد النوافذ: %d)" windows
              ko=sprintf "저장했습니다(창 %d개)" windows } |> inlineLoc
        let deleted = loc "Notices.deleted"
        let groupNotOpen = loc "Notices.groupNotOpen"
        /// Why a saved window was not found, after its app in the restore notice and log.
        let unknownApp = loc "Notices.unknownApp"
        /// The reason, then what to do about it as a sentence of its own, so the two do not read as one.
        let storeApp = loc "Notices.storeApp"
        let noWindowLeft = loc "Notices.noWindowLeft"
        let noWindowAfterStart = loc "Notices.noWindowAfterStart"
        let startFailed reason = { en=sprintf "Couldn’t start the app: %s" reason; zh=sprintf "应用启动失败：%s" reason; zhHant=sprintf "應用程式啟動失敗：%s" reason;
                                   es=sprintf "No se pudo iniciar la aplicación: %s" reason;
                                   fr=sprintf "Impossible de démarrer l’application : %s" reason;
                                   de=sprintf "App konnte nicht gestartet werden: %s" reason;
                                   pt=sprintf "Não foi possível iniciar o aplicativo: %s" reason;
                                   it=sprintf "Impossibile avviare l’app: %s" reason;
                                   ru=sprintf "Не удалось запустить приложение: %s" reason;
                                   hi=sprintf "ऐप शुरू नहीं हो सका: %s" reason;
                                   id=sprintf "Gagal memulai aplikasi: %s" reason;
                                   vi=sprintf "Không thể mở ứng dụng: %s" reason;
                                   tr=sprintf "Uygulama başlatılamadı: %s" reason;
                                   pl=sprintf "Nie udało się uruchomić aplikacji: %s" reason;
                                   nl=sprintf "Kan de app niet starten: %s" reason;
                                   th=sprintf "ไม่สามารถเปิดแอปได้: %s" reason;
                                   uk=sprintf "Не вдалося запустити програму: %s" reason;
                                   ja=sprintf "アプリを起動できません: %s" reason; ar=sprintf "تعذّر تشغيل التطبيق: %s" reason; ko=sprintf "앱을 시작하지 못했습니다: %s" reason } |> inlineLoc
        let appGone = loc "Notices.appGone"
        let notRunning = loc "Notices.notRunning"
        let more count = { en=sprintf "…and %d more" count; zh=sprintf "…另有 %d 个" count; zhHant=sprintf "…另有 %d 個" count;
                           es=sprintf "…y %d más" count;
                           fr=sprintf "…et %d de plus" count;
                           de=sprintf "…und %d weitere" count;
                           pt=sprintf "…e mais %d" count;
                           it=sprintf "…e altri %d" count;
                           ru=sprintf "…и ещё %d" count;
                           hi=sprintf "…और %d अन्य" count;
                           id=sprintf "…dan %d lainnya" count;
                           vi=sprintf "…và %d mục khác" count;
                           tr=sprintf "…ve %d tane daha" count;
                           pl=sprintf "…i jeszcze %d" count;
                           nl=sprintf "…en nog %d" count;
                           th=sprintf "…และอีก %d รายการ" count;
                           uk=sprintf "…і ще %d" count;
                           ja=sprintf "…ほか %d 個" count; ar=sprintf "…و%d أخرى" count; ko=sprintf "…외 %d개" count } |> inlineLoc
        /// The apps whose windows came back, each with how many, at the end of the restore notice.
        let restoredApps apps = { en="Restored: "+apps; zh="已恢复："+apps; zhHant="已還原："+apps;
                                  es="Restaurado: "+apps;
                                  fr="Restauré : "+apps;
                                  de="Wiederhergestellt: "+apps;
                                  pt="Restaurado: "+apps;
                                  it="Ripristinato: "+apps;
                                  ru="Восстановлено: "+apps;
                                  hi="बहाल किए गए: "+apps;
                                  id="Dipulihkan: "+apps;
                                  vi="Đã khôi phục: "+apps;
                                  tr="Geri yüklendi: "+apps;
                                  pl="Przywrócono: "+apps;
                                  nl="Hersteld: "+apps;
                                  th="คืนค่าแล้ว: "+apps;
                                  uk="Відновлено: "+apps;
                                  ja="復元済み: "+apps; ar="تمت الاستعادة: "+apps; ko="복원됨: "+apps } |> inlineLoc

    module General =
        /// The choices of Restore the last session at start.
        let sessionOff = loc "General.sessionOff"
        /// Short, so the choice leaves its row's description room for one line.
        let sessionWindows = loc "General.sessionWindows"
        let sessionApps = loc "General.sessionApps"
        let settingsImportFiles =
            loc "General.settingsImportFiles"
        let settingsFile = loc "General.settingsFile"
        let openFolder = loc "General.openFolder"
        let export = loc "General.export"
        let import = loc "General.import"
        let settingsFileHelp = loc "General.settingsFileHelp"
        let exported = loc "General.exported"
        let reset = loc "General.reset"
        let resetConfirm = loc "General.resetConfirm"
        let resetTitle = loc "General.resetTitle"
        let resetMessage = loc "General.resetMessage"
        let resetAlsoClear = loc "General.resetAlsoClear"
        let resetRestarting path =
            { en=sprintf "Settings were reset. WindowTabs will now restart.\n\nYour previous settings were saved to:\n%s" path
              zh=sprintf "设置已重置。WindowTabs 将重新启动。\n\n原来的设置已保存到：\n%s" path
              zhHant=sprintf "設定已重設。WindowTabs 將重新啟動。\n\n原來的設定已儲存到：\n%s" path;
              es=sprintf "Se restableció la configuración. WindowTabs se reiniciará ahora.\n\nTu configuración anterior se guardó en:\n%s" path;
              fr=sprintf "Les paramètres ont été réinitialisés. WindowTabs va maintenant redémarrer.\n\nVos paramètres précédents ont été enregistrés dans :\n%s" path;
              de=sprintf "Die Einstellungen wurden zurückgesetzt. WindowTabs wird jetzt neu gestartet.\n\nIhre vorherigen Einstellungen wurden gespeichert unter:\n%s" path;
              pt=sprintf "As configurações foram redefinidas. O WindowTabs será reiniciado agora.\n\nSuas configurações anteriores foram salvas em:\n%s" path;
              it=sprintf "Le impostazioni sono state ripristinate. WindowTabs verrà riavviato ora.\n\nLe impostazioni precedenti sono state salvate in:\n%s" path;
              ru=sprintf "Настройки сброшены. WindowTabs сейчас перезапустится.\n\nПредыдущие настройки сохранены в:\n%s" path;
              hi=sprintf "सेटिंग्स रीसेट हो गई हैं। WindowTabs अब फिर से शुरू होगा।\n\nपिछली सेटिंग्स यहाँ सहेजी गई हैं:\n%s" path;
              id=sprintf "Pengaturan telah diatur ulang. WindowTabs akan dimulai ulang sekarang.\n\nPengaturan sebelumnya disimpan di:\n%s" path;
              vi=sprintf "Đã đặt lại cài đặt. WindowTabs sẽ khởi động lại ngay bây giờ.\n\nCài đặt trước đó của bạn đã được lưu tại:\n%s" path;
              tr=sprintf "Ayarlar sıfırlandı. WindowTabs şimdi yeniden başlatılacak.\n\nÖnceki ayarlarınız şuraya kaydedildi:\n%s" path;
              pl=sprintf "Ustawienia zostały zresetowane. WindowTabs zostanie teraz uruchomiony ponownie.\n\nPoprzednie ustawienia zapisano w:\n%s" path;
              nl=sprintf "De instellingen zijn opnieuw ingesteld. WindowTabs wordt nu opnieuw gestart.\n\nUw vorige instellingen zijn opgeslagen in:\n%s" path;
              th=sprintf "รีเซ็ตการตั้งค่าแล้ว WindowTabs จะเริ่มทำงานใหม่ในตอนนี้\n\nบันทึกการตั้งค่าก่อนหน้าของคุณไว้ที่:\n%s" path;
              uk=sprintf "Налаштування скинуто. WindowTabs зараз перезапуститься.\n\nПопередні налаштування збережено у:\n%s" path;
              ja=sprintf "設定をリセットしました。WindowTabs を再起動します。\n\n以前の設定の保存先:\n%s" path
              ar=sprintf "تمت إعادة تعيين الإعدادات. سيُعاد تشغيل WindowTabs الآن.\n\nتم حفظ الإعدادات السابقة في:\n%s" path
              ko=sprintf "설정을 초기화했습니다. WindowTabs를 다시 시작합니다.\n\n이전 설정 저장 위치:\n%s" path } |> inlineLoc
        let importTitle = loc "General.importTitle"
        let notSettingsFile = loc "General.notSettingsFile"
        let importedRestarting path =
            { en=sprintf "Settings imported. WindowTabs will now restart to apply them.\n\nYour previous settings were saved to:\n%s" path
              zh=sprintf "设置已导入。WindowTabs 将重新启动以应用这些设置。\n\n原来的设置已保存到：\n%s" path
              zhHant=sprintf "設定已匯入。WindowTabs 將重新啟動以套用這些設定。\n\n原來的設定已儲存到：\n%s" path;
              es=sprintf "Configuración importada. WindowTabs se reiniciará ahora para aplicarla.\n\nTu configuración anterior se guardó en:\n%s" path;
              fr=sprintf "Paramètres importés. WindowTabs va maintenant redémarrer pour les appliquer.\n\nVos paramètres précédents ont été enregistrés dans :\n%s" path;
              de=sprintf "Einstellungen importiert. WindowTabs wird jetzt neu gestartet, um sie anzuwenden.\n\nIhre vorherigen Einstellungen wurden gespeichert unter:\n%s" path;
              pt=sprintf "Configurações importadas. O WindowTabs será reiniciado agora para aplicá-las.\n\nSuas configurações anteriores foram salvas em:\n%s" path;
              it=sprintf "Impostazioni importate. WindowTabs verrà riavviato ora per applicarle.\n\nLe impostazioni precedenti sono state salvate in:\n%s" path;
              ru=sprintf "Настройки импортированы. WindowTabs сейчас перезапустится, чтобы применить их.\n\nПредыдущие настройки сохранены в:\n%s" path;
              hi=sprintf "सेटिंग्स इम्पोर्ट हो गई हैं। उन्हें लागू करने के लिए WindowTabs अब फिर से शुरू होगा।\n\nपिछली सेटिंग्स यहाँ सहेजी गई हैं:\n%s" path;
              id=sprintf "Pengaturan diimpor. WindowTabs akan dimulai ulang sekarang untuk menerapkannya.\n\nPengaturan sebelumnya disimpan di:\n%s" path;
              vi=sprintf "Đã nhập cài đặt. WindowTabs sẽ khởi động lại ngay bây giờ để áp dụng.\n\nCài đặt trước đó của bạn đã được lưu tại:\n%s" path;
              tr=sprintf "Ayarlar içe aktarıldı. WindowTabs bunları uygulamak için şimdi yeniden başlatılacak.\n\nÖnceki ayarlarınız şuraya kaydedildi:\n%s" path;
              pl=sprintf "Ustawienia zostały zaimportowane. WindowTabs zostanie teraz uruchomiony ponownie, aby je zastosować.\n\nPoprzednie ustawienia zapisano w:\n%s" path;
              nl=sprintf "Instellingen geïmporteerd. WindowTabs wordt nu opnieuw gestart om ze toe te passen.\n\nUw vorige instellingen zijn opgeslagen in:\n%s" path;
              th=sprintf "นำเข้าการตั้งค่าแล้ว WindowTabs จะเริ่มทำงานใหม่เพื่อนำการตั้งค่าไปใช้\n\nบันทึกการตั้งค่าก่อนหน้าของคุณไว้ที่:\n%s" path;
              uk=sprintf "Налаштування імпортовано. WindowTabs зараз перезапуститься, щоб застосувати їх.\n\nПопередні налаштування збережено у:\n%s" path;
              ja=sprintf "設定をインポートしました。適用するために WindowTabs を再起動します。\n\n以前の設定の保存先:\n%s" path
              ar=sprintf "تم استيراد الإعدادات. سيُعاد تشغيل WindowTabs لتطبيقها.\n\nتم حفظ الإعدادات السابقة في:\n%s" path
              ko=sprintf "설정을 가져왔습니다. WindowTabs를 다시 시작하여 적용합니다.\n\n이전 설정 저장 위치:\n%s" path } |> inlineLoc
        let tabMenuHint = loc "General.tabMenuHint"
        let startup = loc "General.startup"
        let tabBehavior = loc "General.tabBehavior"
        let taskbar = loc "General.taskbar"
        let windowSwitcher = loc "General.windowSwitcher"

    module Themes =
        let title = loc "Themes.title"
        let browse = loc "Themes.browse"
        let edit = loc "Themes.edit"
        let duplicate = loc "Themes.duplicate"
        let saveAs = loc "Themes.saveAs"
        let importFile = loc "Themes.importFile"
        let paste = loc "Themes.paste"
        let copy = loc "Themes.copy"
        let exportFile = loc "Themes.exportFile"
        let folder = loc "Themes.folder"
        let reload = loc "Themes.reload"
        let remove = loc "Themes.remove"
        let search = loc "Themes.search"
        let all = loc "Themes.all"
        let classic = loc "Themes.classic"
        let editors = loc "Themes.editors"
        let vivid = loc "Themes.vivid"
        let gradients = loc "Themes.gradients"
        let styled = loc "Themes.styled"
        let tryEffects = loc "Themes.tryEffects"
        let collapseAll = loc "Themes.collapseAll"
        let expandAll = loc "Themes.expandAll"
        let restore = loc "Themes.restore"
        let restoreBuiltin = loc "Themes.restoreBuiltin"
        let confirmRestore = loc "Themes.confirmRestore"
        let inUse = loc "Themes.inUse"
        let personal = loc "Themes.personal"
        let noneFound = loc "Themes.noneFound"
        let alert = loc "Themes.alert"
        let active = loc "Themes.active"
        let inactive = loc "Themes.inactive"
        let hover = loc "Themes.hover"
        let alternate = loc "Themes.alternate"
        let more = loc "Themes.more"
        let editCopy = loc "Themes.editCopy"
        let newTheme = loc "Themes.newTheme"
        let preview = loc "Themes.preview"
        let effects = loc "Themes.effects"
        let accent = loc "Themes.accent"
        let adjustedColor code =
            { en=sprintf "Adjusted to %s" code; zh=sprintf "自动调整为 %s" code; zhHant=sprintf "自動調整為 %s" code
              es=sprintf "Ajustado a %s" code; fr=sprintf "Ajustée à %s" code
              de=sprintf "Angepasst auf %s" code; pt=sprintf "Ajustada para %s" code
              it=sprintf "Adattato a %s" code; ru=sprintf "Изменён на %s" code
              hi=sprintf "बदलकर %s किया गया" code; id=sprintf "Disesuaikan ke %s" code
              vi=sprintf "Đã chỉnh thành %s" code; tr=sprintf "%s olarak ayarlandı" code
              pl=sprintf "Dostosowano do %s" code; nl=sprintf "Aangepast naar %s" code
              th=sprintf "ปรับเป็น %s" code; uk=sprintf "Змінено на %s" code
              ja=sprintf "%s に自動調整" code; ar=sprintf "عُدّل إلى %s" code
              ko=sprintf "%s(으)로 자동 조정" code } |> inlineLoc
        let border = loc "Themes.border"
        let activeInk = loc "Themes.activeInk"
        let inactiveInk = loc "Themes.inactiveInk"
        let fixedColor = loc "Themes.fixedColor"
        let autoColor = loc "Themes.autoColor"
        let followText = loc "Themes.followText"
        let followAccent = loc "Themes.followAccent"
        let followBorder = loc "Themes.followBorder"
        let byBackground = loc "Themes.byBackground"
        let startColor = loc "Themes.startColor"
        let fromAppearance style =
            { en=sprintf "Use Appearance (%s)" style; zh=sprintf "沿用外观（%s）" style; zhHant=sprintf "沿用外觀（%s）" style
              es=sprintf "Usar Apariencia (%s)" style; fr=sprintf "Selon l’apparence (%s)" style
              de=sprintf "Wie Darstellung (%s)" style; pt=sprintf "Usar Aparência (%s)" style
              it=sprintf "Come in Aspetto (%s)" style; ru=sprintf "Как в оформлении (%s)" style
              hi=sprintf "रूप-रंग के अनुसार (%s)" style; id=sprintf "Ikuti Tampilan (%s)" style
              vi=sprintf "Theo Giao diện (%s)" style; tr=sprintf "Görünüm ayarı (%s)" style
              pl=sprintf "Jak w wyglądzie (%s)" style; nl=sprintf "Als vormgeving (%s)" style
              th=sprintf "ใช้ลักษณะที่ปรากฏ (%s)" style; uk=sprintf "Як в оформленні (%s)" style
              ja=sprintf "外観に従う（%s）" style; ar=sprintf "حسب المظهر (%s)" style
              ko=sprintf "모양 설정 따르기(%s)" style } |> inlineLoc
        let systemAccent = loc "Themes.systemAccent"
        let adaptiveAccent = loc "Themes.adaptiveAccent"
        let windowsAllTabs = loc "Themes.windowsAllTabs"
        let windowsActiveTab = loc "Themes.windowsActiveTab"
        let gradient = loc "Themes.gradient"
        let glass = loc "Themes.glass"
        let materials = loc "Themes.materials"
        let metal = loc "Themes.metal"
        let wood = loc "Themes.wood"
        let mountainLake = loc "Themes.mountainLake"
        let carbon = loc "Themes.carbon"
        let foil = loc "Themes.foil"
        let blueprint = loc "Themes.blueprint"
        let film = loc "Themes.film"
        let sketch = loc "Themes.sketch"
        let pixel = loc "Themes.pixel"
        let sticky = loc "Themes.sticky"
        let crystal = loc "Themes.crystal"
        let lcd = loc "Themes.lcd"
        let stitch = loc "Themes.stitch"
        let ink = loc "Themes.ink"
        let win95 = loc "Themes.win95"
        let comic = loc "Themes.comic"
        let cassette = loc "Themes.cassette"
        let neon = loc "Themes.neon"
        let celadon = loc "Themes.celadon"
        let gold = loc "Themes.gold"
        let blurRadius = loc "Themes.blurRadius"
        let tintOpacity = loc "Themes.tintOpacity"
        let glassFallback = loc "Themes.glassFallback"
        let solid = loc "Themes.solid"
        let fill = loc "Themes.fill"
        let imagePaste = loc "Themes.imagePaste"
        let imageUrl = loc "Themes.imageUrl"
        let imageLoad = loc "Themes.imageLoad"
        let imageLoading = loc "Themes.imageLoading"
        let imageLinkError = loc "Themes.imageLinkError"
        let imageCrop = loc "Themes.imageCrop"
        let imageText = loc "Themes.imageText"
        let imageFit = loc "Themes.imageFit"
        let imageZoomIn = loc "Themes.imageZoomIn"
        let imageZoomOut = loc "Themes.imageZoomOut"
        let imagePan = loc "Themes.imagePan"
        let imageLayout = loc "Themes.imageLayout"
        let imageTile = loc "Themes.imageTile"
        let imageStrip = loc "Themes.imageStrip"
        let imageActive = loc "Themes.imageActive"
        let imageEach = loc "Themes.imageEach"
        let imageAdjust = loc "Themes.imageAdjust"
        let imageDrop = loc "Themes.imageDrop"
        let imageError = loc "Themes.imageError"
        let endColor = loc "Themes.endColor"
        let angle = loc "Themes.angle"
        let activeStroke = loc "Themes.activeStroke"
        let inactiveStroke = loc "Themes.inactiveStroke"
        let both = loc "Themes.both"
        let variants = loc "Themes.variants"
        let editing = loc "Themes.editing"
        let invalid = loc "Themes.invalid"
        let nameRequired = loc "Themes.nameRequired"
        let nameUsed = loc "Themes.nameUsed"
        let changed = loc "Themes.changed"
        let tooLarge = loc "Themes.tooLarge"
        let confirmDelete = loc "Themes.confirmDelete"
        let copied = loc "Themes.copied"
        let skipped = loc "Themes.skipped"
        let badGradient = loc "Themes.badGradient"
        let highContrast = loc "Themes.highContrast"

    module Appearance =
        let system = loc "Appearance.system"
        let light = loc "Appearance.light"
        let dark = loc "Appearance.dark"
        let explorerPreview = loc "Appearance.explorerPreview"
        let tabColors = loc "Appearance.tabColors"
        let show = loc "Appearance.show"
        let tabBar = loc "Appearance.tabBar"
        let colorPreset = loc "Appearance.colorPreset"
        let custom = loc "Appearance.custom"
        /// Switcher styles: large icons in a row, or window titles in a column.
        let switcherMagic = loc "Appearance.switcherMagic"
        let switcherWheel = loc "Appearance.switcherWheel"
        let wheelArc = loc "Appearance.wheelArc"
        let wheelCards = loc "Appearance.wheelCards"
        let switcherHorizontal = loc "Appearance.switcherHorizontal"
        let switcherVertical = loc "Appearance.switcherVertical"
        /// Tab styles, in TabStyle.names order.
        let tabStyles =
            [| loc "Appearance.tabStyles.0"
               loc "Appearance.tabStyles.1"
               loc "Appearance.tabStyles.2" |]
        /// The tab colours on which the text is shown darker or lighter than chosen.
        /// Samples of the tab text as chosen and as shown, side by side.
        let textBefore = loc "Appearance.textBefore"
        let textAfter = loc "Appearance.textAfter"
        let colorsByCoding = loc "Appearance.colorsByCoding"
        let textAdjusted = loc "Appearance.textAdjusted"
        /// A colour preset whose colours the user has changed.
        let editedPreset name = { en=sprintf "%s*" name; zh=sprintf "%s*" name; zhHant=sprintf "%s*" name;
                                  es=sprintf "%s*" name;
                                  fr=sprintf "%s*" name;
                                  de=sprintf "%s*" name;
                                  pt=sprintf "%s*" name;
                                  it=sprintf "%s*" name;
                                  ru=sprintf "%s*" name;
                                  hi=sprintf "%s*" name;
                                  id=sprintf "%s*" name;
                                  vi=sprintf "%s*" name;
                                  tr=sprintf "%s*" name;
                                  pl=sprintf "%s*" name;
                                  nl=sprintf "%s*" name;
                                  th=sprintf "%s*" name;
                                  uk=sprintf "%s*" name;
                                  ja=sprintf "%s*" name; ar=sprintf "%s*" name; ko=sprintf "%s*" name } |> inlineLoc
        let resetColors = loc "Appearance.resetColors"
        let swapActiveInactive = loc "Appearance.swapActiveInactive"
        let tabLayout = loc "Appearance.tabLayout"
        let resetTabLayout = loc "Appearance.resetTabLayout"
        let defaultPreset = loc "Appearance.presets.0"
        let slate = loc "Appearance.presets.1"
        let sand = loc "Appearance.presets.2"
        let amber = loc "Appearance.presets.3"
        let windowsAccent = loc "Appearance.presets.4"
        let nord = loc "Themes.nord"
        let dracula = loc "Themes.dracula"
        let solarized = loc "Themes.solarized"
        let gruvbox = loc "Themes.gruvbox"
        let catppuccin = loc "Themes.catppuccin"
        let tokyoNight = loc "Themes.tokyoNight"
        let oneDark = loc "Themes.oneDark"
        let github = loc "Themes.github"
        let vividGreen = loc "Themes.vividGreen"
        let vividOrange = loc "Themes.vividOrange"
        let vividSky = loc "Themes.vividSky"
        let vividRed = loc "Themes.vividRed"
        let underline = loc "Themes.underline"
        let minimalOutline = loc "Themes.minimalOutline"
        let sunsetGradient = loc "Themes.sunsetGradient"
        let auroraGradient = loc "Themes.auroraGradient"
        let sunriseGradient = loc "Themes.sunriseGradient"
        let sakuraGradient = loc "Themes.sakuraGradient"
        let irisGradient = loc "Themes.irisGradient"
        let lagoonGradient = loc "Themes.lagoonGradient"
        let limeGradient = loc "Themes.limeGradient"
        let moonlightGradient = loc "Themes.moonlightGradient"
        let highContrastMono = loc "Themes.highContrastMono"
        let retroTerminal = loc "Themes.retroTerminal"
        let pickerHelp = loc "Appearance.pickerHelp"
        let chooseColor = loc "Appearance.chooseColor"
        let decrease = loc "Appearance.decrease"
        let increase = loc "Appearance.increase"

    module Shortcuts =
        let keyboard = loc "Shortcuts.keyboard"
        /// The card of the two keys that reach everything else: the window search and the palette.
        let startHere = loc "Shortcuts.startHere"
        let startHereNote = loc "Shortcuts.startHereNote"
        let mouse = loc "Shortcuts.mouse"
        /// Cards for the commands that turn settings on or off and open pages, and the app's own.
        let keyboardNote = loc "Shortcuts.keyboardNote"
        /// Hovering the reset button: what it resets and what it leaves.
        let restoreDefaultsHelp = loc "Shortcuts.restoreDefaultsHelp"
        let restoreDefaults = loc "Shortcuts.restoreDefaults"
        let inUse = loc "Shortcuts.inUse"
        let inUseByAnotherApp = loc "Shortcuts.inUseByAnotherApp"
        /// A key pressed for one command that another had: it moves, and the other is left without.
        let takenFrom name = { en=sprintf "Taken from %s" name; zh=sprintf "已从“%s”转移到此处" name; zhHant=sprintf "已從「%s」移至此處" name;
                               es=sprintf "Antes asignado a «%s»" name;
                               fr=sprintf "Auparavant attribué à « %s »" name;
                               de=sprintf "Übernommen von %s" name;
                               pt=sprintf "Antes atribuído a “%s”" name;
                               it=sprintf "Spostata da %s" name;
                               ru=sprintf "Перенесено из «%s»" name;
                               hi=sprintf "पहले “%s” को दिया गया था" name;
                               id=sprintf "Diambil dari %s" name;
                               vi=sprintf "Đã chuyển từ %s" name;
                               tr=sprintf "Şuradan alındı: %s" name;
                               pl=sprintf "Przejęto z: %s" name;
                               nl=sprintf "Overgenomen van %s" name;
                               th=sprintf "ย้ายมาจาก %s" name;
                               uk=sprintf "Перенесено з «%s»" name;
                               ja=sprintf "「%s」から移しました" name; ar=sprintf "نُقل من «%s»" name; ko=sprintf "‘%s’에서 가져왔습니다" name } |> inlineLoc
        // Shortcut field messages are kept short to fit.
        let alreadySet = loc "Shortcuts.alreadySet"
        /// A key pressed, then what was said of it, as "Alt+J: Used by Next tab".
        let keySays key (said:string) = { en=sprintf "%s: %s" key said; zh=sprintf "%s：%s" key said; zhHant=sprintf "%s：%s" key said;
                                          es=sprintf "%s: %s" key said;
                                          fr=sprintf "%s: %s" key said;
                                          de=sprintf "%s: %s" key said;
                                          pt=sprintf "%s: %s" key said;
                                          it=sprintf "%s: %s" key said;
                                          ru=sprintf "%s: %s" key said;
                                          hi=sprintf "%s: %s" key said;
                                          id=sprintf "%s: %s" key said;
                                          vi=sprintf "%s: %s" key said;
                                          tr=sprintf "%s: %s" key said;
                                          pl=sprintf "%s: %s" key said;
                                          nl=sprintf "%s: %s" key said;
                                          th=sprintf "%s: %s" key said;
                                          uk=sprintf "%s: %s" key said;
                                          ja=sprintf "%s: %s" key said; ar=sprintf "%s: %s" key said; ko=sprintf "%s: %s" key said } |> inlineLoc
        /// Alt+Enter, which sets a shortcut in the palette.
        let usedByPalette = loc "Shortcuts.usedByPalette"
        let includeCtrlOrAlt = loc "Shortcuts.includeCtrlOrAlt"
        /// A key of the lists may also be Tab or a function key alone.
        let includeCtrlAltOrTab = loc "Shortcuts.includeCtrlAltOrTab"
        let pressShortcut = loc "Shortcuts.pressShortcut"
        /// For keys sent one after another, as a gesture's may be.
        let pressKeys = loc "Shortcuts.pressKeys"
        let notSet = loc "Shortcuts.notSet"

    /// Commands run by name, from the palette or the command line, that no setting names already.
    module Commands =
        let borderWidth = { caption=TabMenu.borderWidth
                            description=loc "Commands.borderWidth.description"
                            keywords=loc "Commands.borderWidth.keywords" }
        let borderRadius = { caption=TabMenu.borderRadius
                             description=loc "Commands.borderRadius.description"
                             keywords=loc "Commands.borderRadius.keywords" }
        let useGlobalBorder = {
            caption=TabMenu.useGlobalBorder
            description=loc "Commands.useGlobalBorder.description"
            keywords=loc "Commands.useGlobalBorder.keywords" }
        let groupBorderVisible = {
            caption=TabMenu.showGroupBorder
            description=loc "Commands.groupBorderVisible.description"
            keywords=Settings.showGroupBorders.keywords }
        let borderActiveOnly = {
            caption=loc "Commands.borderActiveOnly.caption"
            description=loc "Commands.borderActiveOnly.description"
            keywords=loc "Commands.borderActiveOnly.keywords" }
        let borderTabs = {
            caption=loc "Commands.borderTabs.caption"
            description=loc "Commands.borderTabs.description"
            keywords=loc "Commands.borderTabs.keywords" }
        let borderOpacity = {
            caption=TabMenu.borderOpacity
            description=loc "Commands.borderOpacity.description"
            keywords=loc "Commands.borderOpacity.keywords" }
        let borderColor = { caption=TabMenu.borderColor
                            description=loc "Commands.borderColor.description"
                            keywords=loc "Commands.borderColor.keywords" }
        let switchGroupWindows =
            { caption=loc "Commands.switchGroupWindows.caption"
              description=loc "Commands.switchGroupWindows.description"
              keywords=none }
        let switchToTab number =
            { caption={ en= $"Switch to tab {number}"; zh= $"切换到第 {number} 个标签"; zhHant= $"切換到第 {number} 個分頁"; es= $"Ir a la pestaña {number}";
                        fr= $"Passer à l’onglet {number}"; de= $"Zu Tab {number} wechseln"; pt= $"Ir para a aba {number}";
                        it= $"Passa alla scheda {number}"; ru= $"Перейти на вкладку {number}"; hi= $"टैब {number} पर जाएँ";
                        id= $"Beralih ke tab {number}"; vi= $"Chuyển đến thẻ {number}"; tr= $"{number}. sekmeye geç";
                        pl= $"Przejdź do karty {number}"; nl= $"Naar tabblad {number}"; th= $"ไปที่แท็บ {number}";
                        uk= $"Перейти до вкладки {number}"; ja= $"{number} 番目のタブに切り替える"; ko= $"{number}번째 탭으로 전환";
                        ar= $"التبديل إلى علامة التبويب {number}" } |> inlineLoc
              description=none; keywords=none }
        let private splitWords = loc "Commands.splitWords"
        let splitSwap = { caption=TabMenu.splitSwap
                          description=loc "Commands.splitSwap.description"
                          keywords=splitWords }
        let splitEqualize = { caption=TabMenu.splitEqual
                              description=loc "Commands.splitEqualize.description"
                              keywords=splitWords }
        let splitTurn = { caption=loc "Commands.splitTurn.caption"
                          description=loc "Commands.splitTurn.description"
                          keywords=splitWords }
        let splitClosePane = { caption=loc "Commands.splitClosePane.caption"
                               description=loc "Commands.splitClosePane.description"
                               keywords=splitWords }
        let splitWithNext = { caption=loc "Commands.splitWithNext.caption"
                              description=loc "Commands.splitWithNext.description"
                              keywords=splitWords }
        let splitEnd = { caption=TabMenu.splitMerge
                         description=loc "Commands.splitEnd.description"
                         keywords=splitWords }
        let splitFocusOther = { caption=loc "Commands.splitFocusOther.caption"
                                description=loc "Commands.splitFocusOther.description"
                                keywords=splitWords }
        let private tabWords = loc "Commands.tabWords"
        let openSwitcher = { caption=loc "Commands.openSwitcher.caption"
                             description=loc "Commands.openSwitcher.description"
                             keywords=loc "Commands.openSwitcher.keywords" }
        let renameTab = { caption=loc "Commands.renameTab.caption"
                          description=loc "Commands.renameTab.description"
                          keywords=tabWords }
        let resetTabName = { caption=loc "Commands.resetTabName.caption"
                             description=loc "Commands.resetTabName.description"
                             keywords=tabWords }
        let private pinWords = loc "Commands.pinWords"
        let pinTab = { caption=loc "Commands.pinTab.caption"
                       description=loc "Commands.pinTab.description"
                       keywords=pinWords }
        /// The same command, for a tab already pinned.
        let unpinTab = { pinTab with caption=loc "Commands.unpinTab.caption" }
        let tabColor = { caption=loc "Commands.tabColor.caption"
                         description=loc "Commands.tabColor.description"
                         keywords=loc "Commands.tabColor.keywords" }
        let private colorWords = loc "Commands.colorWords"
        let swapTabColors = { caption=loc "Commands.swapTabColors.caption"
                              description=loc "Commands.swapTabColors.description"
                              keywords=colorWords }
        let resetTabColors = { caption=loc "Commands.resetTabColors.caption"
                               description=loc "Commands.resetTabColors.description"
                               keywords=colorWords }
        let customTabColor = { caption=loc "Commands.customTabColor.caption"
                               description=loc "Commands.customTabColor.description"
                               keywords=colorWords }
        let rememberTabColor = { caption=loc "Commands.rememberTabColor.caption"
                                 description=loc "Commands.rememberTabColor.description"
                                 keywords=colorWords }
        let rememberTitleColor = { caption=Settings.rememberTitleColor
                                   description=loc "Settings.titleExactHint"
                                   keywords=colorWords }
        let rememberTitlePartColor = { caption=Settings.rememberTitlePartColor
                                       description=Settings.titlePartHint
                                       keywords=colorWords }
        let manageTitleColors = { caption=Settings.manageTitleColors; description=none; keywords=colorWords }
        let rememberGroupColor = { caption=loc "Commands.rememberGroupColor.caption"
                                   description=loc "Commands.rememberGroupColor.description"
                                   keywords=colorWords }
        let clearTabColor = { caption=loc "Commands.clearTabColor.caption"
                              description=loc "Commands.clearTabColor.description"
                              keywords=colorWords }
        let moveTabLeft = { caption=loc "Commands.moveTabLeft.caption"
                            description=loc "Commands.moveTabLeft.description"
                            keywords=loc "Commands.moveTabLeft.keywords" }
        let moveTabRight = { caption=loc "Commands.moveTabRight.caption"
                             description=loc "Commands.moveTabRight.description"
                             keywords=loc "Commands.moveTabRight.keywords" }
        let sortTabs = { caption=TabMenu.sortTabs; description=loc "Commands.sortTabs.description"; keywords=loc "Commands.sortTabs.keywords" }
        let closeOtherTabs = { caption=loc "Commands.closeOtherTabs.caption"
                               description=loc "Commands.closeOtherTabs.description"
                               keywords=tabWords }
        let closeTabsAfter = { caption=TabMenu.closeToRight
                               description=loc "Commands.closeTabsAfter.description"
                               keywords=loc "Commands.closeTabsAfter.keywords" }
        let closeAppTabs = { caption=loc "Commands.closeAppTabs.caption"
                             description=loc "Commands.closeAppTabs.description"
                             keywords=tabWords }
        let private iconNote = loc "Commands.iconNote"
        let private tabIconNote = loc "Commands.tabIconNote"
        let tabIcon = { caption=TabMenu.tabIcon; description=tabIconNote; keywords=tabWords }
        let changeTabIcon = { caption=TabMenu.changeTabIcon; description=tabIconNote; keywords=tabWords }
        let restoreTabIcon = { caption=TabMenu.restoreTabIcon; description=loc "Commands.restoreTabIcon.description"; keywords=tabWords }
        let changeGroupIcon = { caption=TabMenu.changeTaskbarIcon; description=iconNote; keywords=loc "Commands.changeGroupIcon.keywords" }
        let restoreGroupIcon = { caption=TabMenu.restoreTaskbarIcon; description=iconNote; keywords=loc "Commands.restoreGroupIcon.keywords" }
        let closeAllTabs = { caption=loc "Commands.closeAllTabs.caption"
                             description=loc "Commands.closeAllTabs.description"
                             keywords=tabWords }
        let detachTab = { caption=loc "Commands.detachTab.caption"
                          description=loc "Commands.detachTab.description"
                          keywords=loc "Commands.detachTab.keywords" }
        let ungroupTabs = { caption=loc "Commands.ungroupTabs.caption"
                            description=loc "Commands.ungroupTabs.description"
                            keywords=loc "Commands.ungroupTabs.keywords" }
        let groupApp = { caption=loc "Commands.groupApp.caption"
                         description=loc "Commands.groupApp.description"
                         keywords=loc "Commands.groupApp.keywords" }
        let newGroupDescription = loc "Commands.newGroupDescription"
        let addExisting = { caption=TabMenu.addExisting; description=loc "Commands.addExisting.description"; keywords=loc "Commands.addExisting.keywords" }
        let moveTabToGroup = { caption=loc "Commands.moveTabToGroup.caption"
                               description=loc "Commands.moveTabToGroup.description"
                               keywords=loc "Commands.moveTabToGroup.keywords" }
        let private groupNote = loc "Commands.groupNote"
        /// A setting's own name for the group in front alone: listed and found beside the setting,
        /// and told apart from it.
        let private forThisGroupSuffix =
            { en=" for this group"; zh="（此分组）"; zhHant="（此群組）";
              es=" (este grupo)";
              fr=" (ce groupe)";
              de=" (diese Gruppe)";
              pt=" (este grupo)";
              it=" (questo gruppo)";
              ru=" (эта группа)";
              hi=" (यह समूह)";
              id=" (grup ini)";
              vi=" (nhóm này)";
              tr=" (bu grup)";
              pl=" (ta grupa)";
              nl=" (deze groep)";
              th=" (กลุ่มนี้)";
              uk=" (ця група)";
              ja="（このグループ）"; ar=" لهذه المجموعة"; ko=" (이 그룹)" } |> inlineLoc
        let private forThisGroup (setting:LocalizedText) (more:string) =
            LocalizedText.dynamic (fun code -> setting.forLanguage code + forThisGroupSuffix.forLanguage code + more)
        let iconsOnly = { caption=forThisGroup TabMenu.showIconsOnly ""; description=loc "Commands.iconsOnly.description"; keywords=loc "Commands.iconsOnly.keywords" }
        let groupTopmost = { caption=loc "Commands.groupTopmost.caption"; description=loc "Commands.groupTopmost.description"; keywords=loc "Commands.groupTopmost.keywords" }
        let keepWindowSizes = { caption=TabMenu.keepWindowSizes; description=loc "Commands.keepWindowSizes.description"
                                keywords=loc "Commands.keepWindowSizes.keywords" }
        let inactiveOffScreen = { caption=TabMenu.transparentMode; description=TabMenu.transparentModeNote; keywords=TabMenu.windowBehavior }
        let groupTabPosition = { caption=forThisGroup Settings.tabPosition.caption "…"; description=groupNote; keywords=loc "Commands.groupTabPosition.keywords" }
        let groupTabAlignment = { caption=forThisGroup Settings.tabAlignment.caption "…"; description=groupNote; keywords=loc "Commands.groupTabAlignment.keywords" }
        let stackByApp = { caption=TabMenu.stackByApp; description=groupNote; keywords=Settings.tabStacking.caption }
        let stackDisplay = { caption=TabMenu.stackDisplay; description=loc "Commands.stackDisplay.description"; keywords=TabMenu.stack }
        let groupColumnWidth = { Settings.tabColumnWidth with caption=forThisGroup Settings.tabColumnWidth.caption "…" }
        let restoreAllGroupDefaults = loc "Commands.restoreAllGroupDefaults"
        let groupDefaults = { caption=forThisGroup TabMenu.useGlobalBorder "…"; description=groupNote; keywords=TabMenu.useGlobalBorder }
        let groupAutoHide = { caption=forThisGroup Settings.autoHide.caption "…"; description=groupNote; keywords=loc "Commands.groupAutoHide.keywords" }
        let combineGroupIcons = { caption=forThisGroup TabMenu.combineTaskbarIcons ""; description=groupNote; keywords=loc "Commands.combineGroupIcons.keywords" }
        let tabsForApp = { caption=loc "Commands.tabsForApp.caption"
                           description=loc "Commands.tabsForApp.description"
                           keywords=loc "Commands.tabsForApp.keywords" }
        let autoGroupApp = { caption=loc "Commands.autoGroupApp.caption"
                             description=loc "Commands.autoGroupApp.description"
                             keywords=loc "Commands.autoGroupApp.keywords" }
        let numberShortcutForApp = { caption=loc "Commands.numberShortcutForApp.caption"
                                     description=loc "Commands.numberShortcutForApp.description"
                                     keywords=loc "Commands.numberShortcutForApp.keywords" }
        let tabShortcutsForApp = { caption=loc "Commands.tabShortcutsForApp.caption"
                                   description=loc "Commands.tabShortcutsForApp.description"
                                   keywords=loc "Commands.tabShortcutsForApp.keywords" }
        let mouseGesturesForApp = { caption=loc "Commands.mouseGesturesForApp.caption"
                                    description=loc "Commands.mouseGesturesForApp.description"
                                    keywords=loc "Commands.mouseGesturesForApp.keywords" }
        let restoreWorkspaceNamed = { caption=loc "Commands.restoreWorkspaceNamed.caption"
                                      description=loc "Commands.restoreWorkspaceNamed.description"
                                      keywords=loc "Commands.restoreWorkspaceNamed.keywords" }
        let deleteWorkspace = { caption=loc "Commands.deleteWorkspace.caption"
                                description=loc "Commands.deleteWorkspace.description"
                                keywords=loc "Commands.deleteWorkspace.keywords" }
        let openSettings = { caption=loc "Commands.openSettings.caption"
                             description=loc "Commands.openSettings.description"
                             keywords=loc "Commands.openSettings.keywords" }
        let private settingsPagePrefix =
            { en="Settings: "; zh="设置："; zhHant="設定：";
              es="Configuración: ";
              fr="Paramètres : ";
              de="Einstellungen: ";
              pt="Configurações: ";
              it="Impostazioni: ";
              ru="Настройки: ";
              hi="सेटिंग: ";
              id="Pengaturan: ";
              vi="Cài đặt: ";
              tr="Ayarlar: ";
              pl="Ustawienia: ";
              nl="Instellingen: ";
              th="การตั้งค่า: ";
              uk="Налаштування: ";
              ja="設定: "; ar="الإعدادات: "; ko="설정: " } |> inlineLoc
        /// One settings page by name, as "Settings: General".
        let settingsPage (page:LocalizedText) =
            { caption=LocalizedText.dynamic (fun code -> settingsPagePrefix.forLanguage code + page.forLanguage code)
              description=none
              keywords=loc "Commands.settingsPage.keywords" }
        let exit = { caption=Tray.exit
                     description=loc "Commands.exit.description"
                     keywords=loc "Commands.exit.keywords" }
        let refreshWindows = { caption=loc "Commands.refreshWindows.caption"
                               description=loc "Commands.refreshWindows.description"
                               keywords=loc "Commands.refreshWindows.keywords" }
        let minimizeWindow = { caption=loc "Commands.minimizeWindow.caption"
                               description=loc "Commands.minimizeWindow.description"
                               keywords=loc "Commands.minimizeWindow.keywords" }
        let toggleMaximizeWindow = { caption=loc "Commands.toggleMaximizeWindow.caption"
                                     description=loc "Commands.toggleMaximizeWindow.description"
                                     keywords=loc "Commands.toggleMaximizeWindow.keywords" }
        let snapWindowLeft = { caption=loc "Commands.snapWindowLeft.caption"
                               description=loc "Commands.snapWindowLeft.description"
                               keywords=loc "Commands.snapWindowLeft.keywords" }
        let snapWindowRight = { caption=loc "Commands.snapWindowRight.caption"
                                description=loc "Commands.snapWindowRight.description"
                                keywords=loc "Commands.snapWindowRight.keywords" }
        let moveWindowNextMonitor = { caption=loc "Commands.moveWindowNextMonitor.caption"
                                      description=loc "Commands.moveWindowNextMonitor.description"
                                      keywords=loc "Commands.moveWindowNextMonitor.keywords" }
        let closeWindow = { caption=loc "Commands.closeWindow.caption"
                            description=loc "Commands.closeWindow.description"
                            keywords=loc "Commands.closeWindow.keywords" }
        let systemScreenshot = { caption=loc "Commands.systemScreenshot.caption"
                                 description=loc "Commands.systemScreenshot.description"
                                 keywords=loc "Commands.systemScreenshot.keywords" }

    /// The group editor's popup.
    module GroupEditor =
        let desktopHint = loc "GroupEditor.desktopHint"
        let compactDesktopHint = loc "GroupEditor.compactDesktopHint"
        let switchFailed = loc "GroupEditor.switchFailed"
        let saveOnDesktop = loc "GroupEditor.saveOnDesktop"
        let currentDesktop = loc "GroupEditor.currentDesktop"
        let emptyDesktop = loc "GroupEditor.emptyDesktop"
        let addDesktop = loc "GroupEditor.addDesktop"
        let removeDesktop = loc "GroupEditor.removeDesktop"
        let lastDesktop = loc "GroupEditor.lastDesktop"
        let desktopChangeFailed = loc "GroupEditor.desktopChangeFailed"
        let renameDesktop = loc "GroupEditor.renameDesktop"
        let renameDesktopAction = LocalizedText.dynamic (fun code -> TabMenu.renameTab.forLanguage code + "…")
        let renameDesktopHint = loc "GroupEditor.renameDesktopHint"
        let renameDesktopFailed = loc "GroupEditor.renameDesktopFailed"
        let saveGroupFirst = loc "GroupEditor.saveGroupFirst"
        let desktopUnavailable = loc "GroupEditor.desktopUnavailable"
        let desktopPending = loc "GroupEditor.desktopPending"
        let moveToDesktop = loc "GroupEditor.moveToDesktop"
        let desktopFailed = loc "GroupEditor.desktopFailed"
        let desktopIncomplete = loc "GroupEditor.desktopIncomplete"
        let noNewWindow =
            loc "GroupEditor.noNewWindow"
        let temporaryTab = loc "GroupEditor.temporaryTab"
        let undo = loc "GroupEditor.undo"
        let redo = loc "GroupEditor.redo"
        let previousDesktops = loc "GroupEditor.previousDesktops"
        let nextDesktops = loc "GroupEditor.nextDesktops"
        let groupByApp = loc "GroupEditor.groupByApp"
        let previews = loc "GroupEditor.previews"
        let previewSetting = {
            caption=loc "GroupEditor.previewSetting.caption"
            description=loc "GroupEditor.previewSetting.description"
            keywords=loc "GroupEditor.previewSetting.keywords" }
        let title = loc "GroupEditor.title"
        let windows count =
            let last = count % 10
            let teen = count % 100 >= 11 && count % 100 <= 14
            let few = last >= 2 && last <= 4 && not teen
            let slavic one several many =
                let noun = if last=1 && not teen then one elif few then several else many
                sprintf "%d %s" count noun
            { en=(if count=1 then "1 window" else sprintf "%d windows" count); zh=sprintf "%d 个窗口" count; zhHant=sprintf "%d 個視窗" count;
              es=(if count=1 then "1 ventana" else sprintf "%d ventanas" count);
              fr=(if count<=1 then sprintf "%d fenêtre" count else sprintf "%d fenêtres" count);
              de=(sprintf "%d Fenster" count);
              pt=(if count=1 then "1 janela" else sprintf "%d janelas" count);
              it=(if count=1 then "1 finestra" else sprintf "%d finestre" count);
              ru=(slavic "окно" "окна" "окон");
              hi=sprintf "%d विंडो" count;
              id=(sprintf "%d jendela" count);
              vi=(sprintf "%d cửa sổ" count);
              tr=(sprintf "%d pencere" count);
              pl=(sprintf "%d %s" count (if count=1 then "okno" elif few then "okna" else "okien"));
              nl=(if count=1 then "1 venster" else sprintf "%d vensters" count);
              th=(sprintf "%d หน้าต่าง" count);
              uk=(slavic "вікно" "вікна" "вікон");
              ja=sprintf "%d 個のウィンドウ" count; ar=arabicWindows count; ko=sprintf "창 %d개" count } |> inlineLoc
        let save = loc "GroupEditor.save"
        let hint = loc "GroupEditor.hint"
        let noGroup = loc "GroupEditor.noGroup"
        /// What saving did.
        let groupedByApp = loc "GroupEditor.groupedByApp"
        let applied moved detached made closed =
            let parts separator = List.filter ((<>) "") >> String.concat separator
            { en=parts ", " [ (if moved=0 then "" elif moved=1 then "1 window moved" else sprintf "%d windows moved" moved)
                              (if detached=0 then "" elif detached=1 then "1 window detached" else sprintf "%d windows detached" detached)
                              (if made=0 then "" elif made=1 then "1 group created" else sprintf "%d groups created" made)
                              (if closed=0 then "" elif closed=1 then "1 window closed" else sprintf "%d windows closed" closed) ]
              zh=String.concat "，" [ if moved<>0 then yield sprintf "移动了 %d 个窗口" moved
                                     if detached<>0 then yield sprintf "移出了 %d 个窗口" detached
                                     if made<>0 then yield sprintf "新建了 %d 个分组" made
                                     if closed<>0 then yield sprintf "关闭了 %d 个窗口" closed ]
              zhHant=String.concat "，" [ if moved<>0 then yield sprintf "移動了 %d 個視窗" moved
                                         if detached<>0 then yield sprintf "移出了 %d 個視窗" detached
                                         if made<>0 then yield sprintf "新增了 %d 個群組" made
                                         if closed<>0 then yield sprintf "關閉了 %d 個視窗" closed ];
              es=parts ", " [ (if moved=0 then "" elif moved=1 then "1 ventana movida" else sprintf "%d ventanas movidas" moved)
                              (if detached=0 then "" elif detached=1 then "1 ventana separada" else sprintf "%d ventanas separadas" detached)
                              (if made=0 then "" elif made=1 then "1 grupo creado" else sprintf "%d grupos creados" made)
                              (if closed=0 then "" elif closed=1 then "1 ventana cerrada" else sprintf "%d ventanas cerradas" closed) ];
              fr=parts ", " [ (if moved=0 then "" elif moved=1 then "1 fenêtre déplacée" else sprintf "%d fenêtres déplacées" moved)
                              (if detached=0 then "" elif detached=1 then "1 fenêtre détachée" else sprintf "%d fenêtres détachées" detached)
                              (if made=0 then "" elif made=1 then "1 groupe créé" else sprintf "%d groupes créés" made)
                              (if closed=0 then "" elif closed=1 then "1 fenêtre fermée" else sprintf "%d fenêtres fermées" closed) ];
              de=parts ", " [ (if moved=0 then "" elif moved=1 then "1 Fenster verschoben" else sprintf "%d Fenster verschoben" moved)
                              (if detached=0 then "" elif detached=1 then "1 Fenster herausgelöst" else sprintf "%d Fenster herausgelöst" detached)
                              (if made=0 then "" elif made=1 then "1 Gruppe erstellt" else sprintf "%d Gruppen erstellt" made)
                              (if closed=0 then "" elif closed=1 then "1 Fenster geschlossen" else sprintf "%d Fenster geschlossen" closed) ];
              pt=parts ", " [ (if moved=0 then "" elif moved=1 then "1 janela movida" else sprintf "%d janelas movidas" moved)
                              (if detached=0 then "" elif detached=1 then "1 janela removida do grupo" else sprintf "%d janelas removidas do grupo" detached)
                              (if made=0 then "" elif made=1 then "1 grupo criado" else sprintf "%d grupos criados" made)
                              (if closed=0 then "" elif closed=1 then "1 janela fechada" else sprintf "%d janelas fechadas" closed) ];
              it=parts ", " [ (if moved=0 then "" elif moved=1 then "1 finestra spostata" else sprintf "%d finestre spostate" moved)
                              (if detached=0 then "" elif detached=1 then "1 finestra separata" else sprintf "%d finestre separate" detached)
                              (if made=0 then "" elif made=1 then "1 gruppo creato" else sprintf "%d gruppi creati" made)
                              (if closed=0 then "" elif closed=1 then "1 finestra chiusa" else sprintf "%d finestre chiuse" closed) ];
              ru=parts ", " [ (if moved=0 then "" else sprintf "перемещено окон: %d" moved)
                              (if detached=0 then "" else sprintf "отделено окон: %d" detached)
                              (if made=0 then "" else sprintf "создано групп: %d" made)
                              (if closed=0 then "" else sprintf "закрыто окон: %d" closed) ];
              hi=parts ", " [ (if moved=0 then "" elif moved=1 then "1 विंडो स्थानांतरित की गई" else sprintf "%d विंडो स्थानांतरित की गईं" moved)
                              (if detached=0 then "" elif detached=1 then "1 विंडो अलग की गई" else sprintf "%d विंडो अलग की गईं" detached)
                              (if made=0 then "" elif made=1 then "1 समूह बनाया गया" else sprintf "%d समूह बनाए गए" made)
                              (if closed=0 then "" elif closed=1 then "1 विंडो बंद की गई" else sprintf "%d विंडो बंद की गईं" closed) ];
              id=parts ", " [ (if moved=0 then "" else sprintf "%d jendela dipindahkan" moved)
                              (if detached=0 then "" else sprintf "%d jendela dipisahkan" detached)
                              (if made=0 then "" else sprintf "%d grup dibuat" made)
                              (if closed=0 then "" else sprintf "%d jendela ditutup" closed) ];
              vi=parts ", " [ (if moved=0 then "" else sprintf "đã chuyển %d cửa sổ" moved)
                              (if detached=0 then "" else sprintf "đã tách %d cửa sổ" detached)
                              (if made=0 then "" else sprintf "đã tạo %d nhóm" made)
                              (if closed=0 then "" else sprintf "đã đóng %d cửa sổ" closed) ];
              tr=parts ", " [ (if moved=0 then "" else sprintf "%d pencere taşındı" moved)
                              (if detached=0 then "" else sprintf "%d pencere ayrıldı" detached)
                              (if made=0 then "" else sprintf "%d grup oluşturuldu" made)
                              (if closed=0 then "" else sprintf "%d pencere kapatıldı" closed) ];
              pl=parts ", " [ (if moved=0 then "" else sprintf "przeniesione okna: %d" moved)
                              (if detached=0 then "" else sprintf "odłączone okna: %d" detached)
                              (if made=0 then "" else sprintf "utworzone grupy: %d" made)
                              (if closed=0 then "" else sprintf "zamknięte okna: %d" closed) ];
              nl=parts ", " [ (if moved=0 then "" elif moved=1 then "1 venster verplaatst" else sprintf "%d vensters verplaatst" moved)
                              (if detached=0 then "" elif detached=1 then "1 venster losgemaakt" else sprintf "%d vensters losgemaakt" detached)
                              (if made=0 then "" elif made=1 then "1 groep gemaakt" else sprintf "%d groepen gemaakt" made)
                              (if closed=0 then "" elif closed=1 then "1 venster gesloten" else sprintf "%d vensters gesloten" closed) ];
              th=parts ", " [ (if moved=0 then "" else sprintf "ย้าย %d หน้าต่าง" moved)
                              (if detached=0 then "" else sprintf "แยก %d หน้าต่าง" detached)
                              (if made=0 then "" else sprintf "สร้าง %d กลุ่ม" made)
                              (if closed=0 then "" else sprintf "ปิด %d หน้าต่าง" closed) ];
              uk=parts ", " [ (if moved=0 then "" else sprintf "переміщено вікон: %d" moved)
                              (if detached=0 then "" else sprintf "відокремлено вікон: %d" detached)
                              (if made=0 then "" else sprintf "створено груп: %d" made)
                              (if closed=0 then "" else sprintf "закрито вікон: %d" closed) ];
              ja=parts "。" [ (if moved=0 then "" else sprintf "%d 個のウィンドウを移動しました" moved); (if detached=0 then "" else sprintf "%d 個のウィンドウを外しました" detached); (if made=0 then "" else sprintf "%d 個のグループを作成しました" made); (if closed=0 then "" else sprintf "%d 個のウィンドウを閉じました" closed) ]
              ar=String.concat "، " [ if moved<>0 then yield "نُقلت " + arabicWindows moved
                                      if detached<>0 then yield "فُصلت " + arabicWindows detached
                                      if made<>0 then yield "أُنشئت " + arabicGroups made
                                      if closed<>0 then yield "أُغلقت " + arabicWindows closed ]
              ko=parts ". " [ (if moved=0 then "" else sprintf "창 %d개를 이동했습니다" moved); (if detached=0 then "" else sprintf "창 %d개를 그룹에서 분리했습니다" detached); (if made=0 then "" else sprintf "그룹 %d개를 만들었습니다" made); (if closed=0 then "" else sprintf "창 %d개를 닫았습니다" closed) ] } |> inlineLoc
        let nothingChanged = loc "GroupEditor.nothingChanged"
        let dropHere = loc "GroupEditor.dropHere"
        /// Said in the footer while the split button's slots are still empty.
        let emptyCellsClose count =
            { en=(if count=1 then "Saving will remove 1 empty pane." else sprintf "Saving will remove %d empty panes." count)
              zh=sprintf "保存时将移除 %d 个空窗格。" count
              zhHant=sprintf "儲存時會移除 %d 個空白窗格。" count;
              es=(if count=1 then "Al guardar se eliminará un panel vacío." else sprintf "Al guardar se eliminarán %d paneles vacíos." count);
              fr=(if count=1 then "Un volet vide sera supprimé à l’enregistrement." else sprintf "%d volets vides seront supprimés à l’enregistrement." count);
              de=(if count=1 then "Beim Speichern wird ein leerer Bereich entfernt." else sprintf "Beim Speichern werden %d leere Bereiche entfernt." count);
              pt=(if count=1 then "Um painel vazio será removido ao salvar." else sprintf "%d painéis vazios serão removidos ao salvar." count);
              it=(if count=1 then "Al salvataggio verrà rimosso un riquadro vuoto." else sprintf "Al salvataggio verranno rimossi %d riquadri vuoti." count);
              ru=(if count=1 then "При сохранении будет удалена одна пустая панель." else sprintf "При сохранении будут удалены пустые панели (%d)." count);
              hi=(if count=1 then "सहेजने पर एक खाली फलक हट जाएगा।" else sprintf "सहेजने पर %d खाली फलक हट जाएँगे।" count);
              id=(if count=1 then "Satu panel kosong akan dihapus saat disimpan." else sprintf "%d panel kosong akan dihapus saat disimpan." count);
              vi=(if count=1 then "Một ngăn trống sẽ bị xóa khi lưu." else sprintf "%d ngăn trống sẽ bị xóa khi lưu." count);
              tr=(if count=1 then "Kaydettiğinizde bir boş bölme kaldırılacak." else sprintf "Kaydettiğinizde %d boş bölme kaldırılacak." count);
              pl=(if count=1 then "Przy zapisie zostanie usunięty jeden pusty panel." else sprintf "Przy zapisie zostaną usunięte puste panele (%d)." count);
              nl=(if count=1 then "Bij het opslaan wordt één leeg deelvenster verwijderd." else sprintf "Bij het opslaan worden %d lege deelvensters verwijderd." count);
              th=(if count=1 then "ระบบจะลบบานหน้าต่างว่าง 1 บานเมื่อบันทึก" else sprintf "ระบบจะลบบานหน้าต่างว่าง %d บานเมื่อบันทึก" count);
              uk=(if count=1 then "Під час збереження буде видалено одну порожню панель." else sprintf "Під час збереження буде видалено порожні панелі (%d)." count);
              ja=sprintf "保存すると空のペインが %d 個削除されます。" count
              ar=sprintf "عدد الأجزاء الفارغة التي ستُزال عند الحفظ: %d" count
              ko=sprintf "저장하면 빈 창 영역 %d개가 제거됩니다." count } |> inlineLoc
        let splitButton = loc "GroupEditor.splitButton"
        let private slavic count one several many =
            let last = count % 10
            let teen = count % 100 >= 11 && count % 100 <= 14
            let noun = if last=1 && not teen then one elif last>=2 && last<=4 && not teen then several else many
            sprintf "%d %s" count noun
        let private polish count one several many =
            slavic count (if count=1 then one else many) several many
        /// Keep the desktop tab to one count. A desktop may have only loose windows.
        let desktopCount groups loose =
            if groups=0 then (if loose=0 then emptyDesktop else windows loose) else
            let number one many = sprintf "%d %s" groups (if groups=1 then one else many)
            LocalizedText.dynamic (function
                | "zh" -> sprintf "%d 组" groups
                | "zh-Hant" -> sprintf "%d 組" groups
                | "es" | "pt-BR" -> number "grupo" "grupos"
                | "fr" -> number "groupe" "groupes"
                | "de" -> number "Gruppe" "Gruppen"
                | "it" -> number "gruppo" "gruppi"
                | "ru" -> slavic groups "группа" "группы" "групп"
                | "hi" -> sprintf "%d समूह" groups
                | "id" | "tr" -> sprintf "%d grup" groups
                | "vi" -> sprintf "%d nhóm" groups
                | "pl" -> polish groups "grupa" "grupy" "grup"
                | "nl" -> number "groep" "groepen"
                | "th" -> sprintf "%d กลุ่ม" groups
                | "uk" -> slavic groups "група" "групи" "груп"
                | "ja" -> sprintf "%d グループ" groups
                | "ar" -> arabicGroups groups
                | "ko" -> sprintf "그룹 %d개" groups
                | _ -> number "group" "groups")
        /// The title's count of rows and of windows in all.
        let summary groups windows =
            { en=sprintf "%d %s, %d %s" groups (if groups=1 then "group" else "groups") windows (if windows=1 then "window" else "windows")
              zh=sprintf "%d 个分组，共 %d 个窗口" groups windows
              zhHant=sprintf "%d 個群組，共 %d 個視窗" groups windows;
              es=sprintf "%d %s, %d %s" groups (if groups=1 then "grupo" else "grupos") windows (if windows=1 then "ventana" else "ventanas");
              fr=sprintf "%d %s, %d %s" groups (if groups<=1 then "groupe" else "groupes") windows (if windows<=1 then "fenêtre" else "fenêtres");
              de=sprintf "%d %s, %d Fenster" groups (if groups=1 then "Gruppe" else "Gruppen") windows;
              pt=sprintf "%d %s, %d %s" groups (if groups=1 then "grupo" else "grupos") windows (if windows=1 then "janela" else "janelas");
              it=sprintf "%d %s, %d %s" groups (if groups=1 then "gruppo" else "gruppi") windows (if windows=1 then "finestra" else "finestre");
              ru=sprintf "%s, %s" (slavic groups "группа" "группы" "групп") (slavic windows "окно" "окна" "окон");
              hi=sprintf "%d समूह, %d विंडो" groups windows;
              id=sprintf "%d grup, %d jendela" groups windows;
              vi=sprintf "%d nhóm, %d cửa sổ" groups windows;
              tr=sprintf "%d grup, %d pencere" groups windows;
              pl=sprintf "%s, %s" (polish groups "grupa" "grupy" "grup") (polish windows "okno" "okna" "okien");
              nl=sprintf "%d %s, %d %s" groups (if groups=1 then "groep" else "groepen") windows (if windows=1 then "venster" else "vensters");
              th=sprintf "%d กลุ่ม, %d หน้าต่าง" groups windows;
              uk=sprintf "%s, %s" (slavic groups "група" "групи" "груп") (slavic windows "вікно" "вікна" "вікон");
              ja=sprintf "グループ %d、ウィンドウ %d" groups windows
              ar=sprintf "عدد المجموعات: %d، عدد النوافذ: %d" groups windows
              ko=sprintf "그룹 %d개, 창 %d개" groups windows } |> inlineLoc
        /// The bin's label, and what it says while empty.
        let closeBin = loc "GroupEditor.closeBin"
        let closeBinEmpty = loc "GroupEditor.closeBinEmpty"
        /// The row menu's item that puts every window of the row in the bin.
        let closeRow = loc "GroupEditor.closeRow"
        /// The band under the rows that starts a row of one, and the tab menu's item for it.
        let newGroup = loc "GroupEditor.newGroup"
        /// The row of the windows in no group, shown only while there are any, to drag from.
        let notGrouped = loc "GroupEditor.notGrouped"
        /// The tab's menu: into another row, listed by their first tabs.
        let moveTo = loc "GroupEditor.moveTo"
        let closeOnSave = loc "GroupEditor.closeOnSave"
        let closeSelectedOnSave = loc "GroupEditor.closeSelectedOnSave"
        /// A window in the bin, kept open after all: back among those with no group.
        let keepOpen = loc "GroupEditor.keepOpen"
        /// The tab menu's first item: the window itself to the front.
        let goToWindow = loc "GroupEditor.goToWindow"
        let expandRow = loc "GroupEditor.expandRow"
        let collapseRow = loc "GroupEditor.collapseRow"
        /// In the loose row while no window is on its own: what the row is for.
        let overviewHint = loc "GroupEditor.overviewHint"
        /// For a window in a pane: it stays a tab of its group, out of the split.
        let leavePane = loc "GroupEditor.leavePane"
        /// The row's menu, from a right click on its empty room.
        let mergeInto = loc "GroupEditor.mergeInto"
        let ungroup = loc "GroupEditor.ungroup"

    module CommandLine =
        /// Shown for --help: the options, then examples to copy.
        let usage = loc "CommandLine.usage"
        let unknownCommand id = { en=sprintf "Unknown command “%s”. Run WindowTabs --commands to list available commands." id; zh=sprintf "找不到命令“%s”。运行 WindowTabs --commands 查看可用命令。" id; zhHant=sprintf "找不到命令「%s」。執行 WindowTabs --commands 可查看可用的命令。" id;
                                  es=sprintf "No se reconoce el comando «%s». Ejecuta WindowTabs --commands para ver los comandos disponibles." id;
                                  fr=sprintf "Commande « %s » introuvable. Exécutez WindowTabs --commands pour afficher la liste des commandes." id;
                                  de=sprintf "Unbekannter Befehl „%s“. Mit WindowTabs --commands zeigen Sie die verfügbaren Befehle an." id;
                                  pt=sprintf "Comando “%s” não encontrado. Execute WindowTabs --commands para ver os comandos disponíveis." id;
                                  it=sprintf "Comando «%s» non trovato. Esegui WindowTabs --commands per vedere i comandi disponibili." id;
                                  ru=sprintf "Команда %s не найдена. --commands выводит список команд." id;
                                  hi=sprintf "“%s” नाम की कोई कमांड नहीं मिली। उपलब्ध कमांड देखने के लिए WindowTabs --commands चलाएँ।" id;
                                  id=sprintf "Tidak ada perintah bernama %s. --commands menampilkan daftarnya." id;
                                  vi=sprintf "Không có lệnh nào tên là %s. Dùng --commands để xem danh sách." id;
                                  tr=sprintf "%s adında bir komut yok. --commands tüm komutları listeler." id;
                                  pl=sprintf "Nie ma polecenia o nazwie %s. --commands wyświetla ich listę." id;
                                  nl=sprintf "Er bestaat geen opdracht met de naam %s. --commands geeft een overzicht." id;
                                  th=sprintf "ไม่มีคำสั่งชื่อ %s ใช้ --commands เพื่อดูรายการทั้งหมด" id;
                                  uk=sprintf "Команди %s не існує. --commands виводить список команд." id;
                                  ja=sprintf "「%s」というコマンドが見つかりません。WindowTabs --commands で一覧を確認してください。" id; ar=sprintf "تعذّر العثور على الأمر «%s». نفّذ WindowTabs --commands لعرض الأوامر المتاحة." id; ko=sprintf "‘%s’ 명령을 찾을 수 없습니다. WindowTabs --commands를 실행해 사용 가능한 명령을 확인하세요." id } |> inlineLoc
        let unavailable caption = { en=sprintf "The command “%s” is currently unavailable." caption; zh=sprintf "当前无法执行命令“%s”。" caption; zhHant=sprintf "目前無法執行命令「%s」。" caption;
                                    es=sprintf "El comando «%s» no está disponible en este momento." caption;
                                    fr=sprintf "La commande « %s » n’est pas disponible pour le moment." caption;
                                    de=sprintf "Der Befehl „%s“ ist derzeit nicht verfügbar." caption;
                                    pt=sprintf "O comando “%s” não está disponível no momento." caption;
                                    it=sprintf "Il comando «%s» non è disponibile al momento." caption;
                                    ru=sprintf "Команда «%s» сейчас недоступна." caption;
                                    hi=sprintf "“%s” कमांड अभी उपलब्ध नहीं है।" caption;
                                    id=sprintf "Perintah “%s” saat ini tidak tersedia." caption;
                                    vi=sprintf "Hiện không thể chạy lệnh “%s”." caption;
                                    tr=sprintf "“%s” komutu şu anda kullanılamıyor." caption;
                                    pl=sprintf "Polecenie „%s” jest teraz niedostępne." caption;
                                    nl=sprintf "De opdracht ‘%s’ is momenteel niet beschikbaar." caption;
                                    th=sprintf "ไม่สามารถใช้คำสั่ง “%s” ได้ในขณะนี้" caption;
                                    uk=sprintf "Команда «%s» зараз недоступна." caption;
                                    ja=sprintf "現在、コマンド「%s」は実行できません。" caption; ar=sprintf "الأمر «%s» غير متاح حاليًا." caption; ko=sprintf "지금은 ‘%s’ 명령을 실행할 수 없습니다." caption } |> inlineLoc
        /// A command line that is not one: what was wrong, and where to look.
        let unknownOption word = { en=sprintf "Unknown option %s." word; zh=sprintf "无法识别选项“%s”。" word; zhHant=sprintf "無法辨識選項「%s」。" word;
                                   es=sprintf "Opción desconocida: %s." word;
                                   fr=sprintf "Option inconnue : %s." word;
                                   de=sprintf "Unbekannte Option %s." word;
                                   pt=sprintf "Opção desconhecida: %s." word;
                                   it=sprintf "Opzione sconosciuta: %s." word;
                                   ru=sprintf "Неизвестный параметр %s." word;
                                   hi=sprintf "अज्ञात विकल्प %s।" word;
                                   id=sprintf "Opsi tidak dikenal: %s." word;
                                   vi=sprintf "Tùy chọn không xác định: %s." word;
                                   tr=sprintf "Bilinmeyen seçenek: %s." word;
                                   pl=sprintf "Nieznana opcja %s." word;
                                   nl=sprintf "Onbekende optie %s." word;
                                   th=sprintf "ตัวเลือกที่ไม่รู้จัก %s" word;
                                   uk=sprintf "Невідомий параметр %s." word;
                                   ja=sprintf "「%s」は不明なオプションです。" word; ar=sprintf "الخيار «%s» غير معروف." word; ko=sprintf "‘%s’ 옵션을 인식할 수 없습니다." word } |> inlineLoc
        let didYouMean option = { en=sprintf "Did you mean %s?" option; zh=sprintf "你想输入的是 %s 吗？" option; zhHant=sprintf "您要輸入的是 %s 嗎？" option;
                                  es=sprintf "¿Quisiste decir %s?" option;
                                  fr=sprintf "Vouliez-vous dire %s ?" option;
                                  de=sprintf "Meinten Sie %s?" option;
                                  pt=sprintf "Você quis dizer %s?" option;
                                  it=sprintf "Intendevi %s?" option;
                                  ru=sprintf "Вы имели в виду %s?" option;
                                  hi=sprintf "क्या आपका मतलब %s था?" option;
                                  id=sprintf "Apakah maksud Anda %s?" option;
                                  vi=sprintf "Ý bạn là %s?" option;
                                  tr=sprintf "%s mi demek istediniz?" option;
                                  pl=sprintf "Czy chodziło o %s?" option;
                                  nl=sprintf "Bedoelde u %s?" option;
                                  th=sprintf "คุณหมายถึง %s หรือไม่?" option;
                                  uk=sprintf "Ви мали на увазі %s?" option;
                                  ja=sprintf "「%s」のことですか？" option; ar=sprintf "هل تقصد %s؟" option; ko=sprintf "‘%s’ 옵션을 입력하려고 하셨나요?" option } |> inlineLoc
        let noValue option = { en=sprintf "Option %s takes no arguments." option;
                               zh=sprintf "选项 %s 后不能添加参数。" option;
                               zhHant=sprintf "選項 %s 後面不能加上引數。" option;
                               es=sprintf "La opción %s no admite argumentos." option;
                               fr=sprintf "L’option %s n’accepte aucun argument." option;
                               de=sprintf "Die Option %s akzeptiert keine Argumente." option;
                               pt=sprintf "A opção %s não aceita argumentos." option;
                               it=sprintf "L’opzione %s non accetta argomenti." option;
                               ru=sprintf "Параметр %s не принимает аргументов." option;
                               hi=sprintf "विकल्प %s के साथ कोई आर्ग्युमेंट न दें।" option;
                               id=sprintf "Opsi %s tidak menerima argumen." option;
                               vi=sprintf "Tùy chọn %s không nhận đối số." option;
                               tr=sprintf "%s seçeneği bağımsız değişken almaz." option;
                               pl=sprintf "Opcja %s nie przyjmuje argumentów." option;
                               nl=sprintf "De optie %s accepteert geen argumenten." option;
                               th=sprintf "ตัวเลือก %s ไม่รับอาร์กิวเมนต์" option;
                               uk=sprintf "Параметр %s не приймає аргументів." option;
                               ja=sprintf "オプション %s に引数は指定できません。" option;
                               ko=sprintf "%s 옵션에는 인수를 지정할 수 없습니다." option;
                               ar=sprintf "لا يقبل الخيار %s أي وسائط." option } |> inlineLoc
        let needsValue option = { en=sprintf "Option %s requires a value." option; zh=sprintf "请为选项 %s 指定一个值。" option; zhHant=sprintf "請為選項 %s 指定一個值。" option;
                                  es=sprintf "La opción %s requiere un valor." option;
                                  fr=sprintf "L’option %s nécessite une valeur." option;
                                  de=sprintf "Die Option %s erfordert einen Wert." option;
                                  pt=sprintf "A opção %s requer um valor." option;
                                  it=sprintf "L’opzione %s richiede un valore." option;
                                  ru=sprintf "Укажите значение для параметра %s." option;
                                  hi=sprintf "विकल्प %s के लिए एक मान दें।" option;
                                  id=sprintf "Opsi %s memerlukan nilai." option;
                                  vi=sprintf "Cần chỉ định giá trị cho tùy chọn %s." option;
                                  tr=sprintf "%s seçeneği bir değer gerektirir." option;
                                  pl=sprintf "Opcja %s wymaga wartości." option;
                                  nl=sprintf "Voor de optie %s is een waarde vereist." option;
                                  th=sprintf "โปรดระบุค่าสำหรับตัวเลือก %s" option;
                                  uk=sprintf "Укажіть значення параметра %s." option;
                                  ja=sprintf "オプション %s に値を指定してください。" option; ar=sprintf "يتطلّب الخيار %s قيمة." option; ko=sprintf "%s 옵션에 값을 지정하세요." option } |> inlineLoc
        let seeHelp = loc "CommandLine.seeHelp"
        let noSuchChoice wanted (choices:string list) =
            let listed = System.String.Join(", ",choices)
            { en=sprintf "“%s” is not one of the available choices (%s)." wanted listed; zh=sprintf "没有“%s”这一项。请选择以下选项之一：%s" wanted listed; zhHant=sprintf "找不到「%s」。請從下列選項中選擇：%s" wanted listed;
              es=sprintf "No existe ninguna opción llamada %s. Las opciones son: %s" wanted listed;
              fr=sprintf "« %s » ne figure pas parmi les choix disponibles (%s)." wanted listed;
              de=sprintf "„%s“ ist keine gültige Auswahl. Verfügbar sind %s." wanted listed;
              pt=sprintf "Não existe nenhuma opção chamada %s. As opções são: %s" wanted listed;
              it=sprintf "«%s» non è tra le opzioni disponibili (%s)." wanted listed;
              ru=sprintf "Вариант %s не найден. Доступные варианты: %s" wanted listed;
              hi=sprintf "%s नाम का कोई विकल्प नहीं है। उपलब्ध विकल्प: %s" wanted listed;
              id=sprintf "Tidak ada pilihan bernama %s. Pilihan yang tersedia: %s" wanted listed;
              vi=sprintf "Không có lựa chọn nào tên là %s. Các lựa chọn gồm: %s" wanted listed;
              tr=sprintf "%s adında bir seçenek yok. Seçenekler: %s" wanted listed;
              pl=sprintf "Nie ma opcji o nazwie %s. Dostępne opcje: %s" wanted listed;
              nl=sprintf "Er is geen keuze met de naam %s. De keuzes zijn: %s" wanted listed;
              th=sprintf "ไม่มีตัวเลือกชื่อ %s ตัวเลือกที่ใช้ได้: %s" wanted listed;
              uk=sprintf "Варіант %s не знайдено. Доступні варіанти: %s" wanted listed;
              ja=sprintf "「%s」は選べません。次のいずれかを指定してください：%s" wanted listed; ar=sprintf "لا يوجد خيار باسم %s. الخيارات: %s" wanted listed; ko=sprintf "‘%s’ 항목을 찾을 수 없습니다. 다음 중에서 선택하세요. %s" wanted listed } |> inlineLoc
        let noSuchWorkspace name = { en=sprintf "Workspace “%s” was not found." name; zh=sprintf "找不到工作区“%s”。" name; zhHant=sprintf "找不到工作區「%s」。" name;
                                     es=sprintf "No existe ningún espacio de trabajo llamado %s." name;
                                     fr=sprintf "Espace de travail « %s » introuvable." name;
                                     de=sprintf "Es gibt keinen Arbeitsbereich namens %s." name;
                                     pt=sprintf "Não existe nenhum espaço de trabalho chamado %s." name;
                                     it=sprintf "Area di lavoro «%s» non trovata." name;
                                     ru=sprintf "Рабочее пространство %s не найдено." name;
                                     hi=sprintf "%s नाम का कोई कार्यस्थान नहीं है।" name;
                                     id=sprintf "Tidak ada ruang kerja bernama %s." name;
                                     vi=sprintf "Không có không gian làm việc nào tên là %s." name;
                                     tr=sprintf "%s adında bir çalışma alanı yok." name;
                                     pl=sprintf "Nie ma obszaru roboczego o nazwie %s." name;
                                     nl=sprintf "Er bestaat geen werkruimte met de naam %s." name;
                                     th=sprintf "ไม่มีพื้นที่ทำงานชื่อ %s" name;
                                     uk=sprintf "Робочий простір %s не знайдено." name;
                                     ja=sprintf "%s というワークスペースはありません。" name; ar=sprintf "لا توجد مساحة عمل باسم %s." name; ko=sprintf "‘%s’ 작업 공간을 찾을 수 없습니다." name } |> inlineLoc
        let notListening = loc "CommandLine.notListening"

    /// The tab search box.
    module TabSearch =
        let prompt = loc "TabSearch.prompt"
        let noMatches = loc "TabSearch.noMatches"
        /// Beside a window on another virtual desktop that has no name of its own.
        let desktop number = { en=sprintf "Desktop %d" number; zh=sprintf "桌面 %d" number; zhHant=sprintf "桌面 %d" number;
                               es=sprintf "Escritorio %d" number;
                               fr=sprintf "Bureau %d" number;
                               de=sprintf "Desktop %d" number;
                               pt=sprintf "Área de trabalho %d" number;
                               it=sprintf "Desktop %d" number;
                               ru=sprintf "Рабочий стол %d" number;
                               hi=sprintf "डेस्कटॉप %d" number;
                               id=sprintf "Desktop %d" number;
                               vi=sprintf "Màn hình nền %d" number;
                               tr=sprintf "Masaüstü %d" number;
                               pl=sprintf "Pulpit %d" number;
                               nl=sprintf "Bureaublad %d" number;
                               th=sprintf "เดสก์ท็อป %d" number;
                               uk=sprintf "Робочий стіл %d" number;
                               ja=sprintf "デスクトップ %d" number; ar=sprintf "سطح المكتب %d" number; ko=sprintf "데스크톱 %d" number } |> inlineLoc
        let otherDesktop = loc "TabSearch.otherDesktop"
        let groupTabs count = { en=sprintf "This group · %d" count; zh=sprintf "当前分组 · %d" count; zhHant=sprintf "目前群組 · %d" count;
                                es=sprintf "Este grupo · %d" count;
                                fr=sprintf "Ce groupe · %d" count;
                                de=sprintf "Diese Gruppe · %d" count;
                                pt=sprintf "Este grupo · %d" count;
                                it=sprintf "Questo gruppo · %d" count;
                                ru=sprintf "Эта группа · %d" count;
                                hi=sprintf "यह समूह · %d" count;
                                id=sprintf "Grup ini · %d" count;
                                vi=sprintf "Nhóm này · %d" count;
                                tr=sprintf "Bu grup · %d" count;
                                pl=sprintf "Ta grupa · %d" count;
                                nl=sprintf "Deze groep · %d" count;
                                th=sprintf "กลุ่มนี้ · %d" count;
                                uk=sprintf "Ця група · %d" count;
                                ja=sprintf "このグループ · %d" count; ar=sprintf "هذه المجموعة · %d" count; ko=sprintf "이 그룹 · %d" count } |> inlineLoc
        let allTabs count = { en=sprintf "All windows · %d" count; zh=sprintf "全部窗口 · %d" count; zhHant=sprintf "所有視窗 · %d" count;
                              es=sprintf "Todas las ventanas · %d" count;
                              fr=sprintf "Toutes les fenêtres · %d" count;
                              de=sprintf "Alle Fenster · %d" count;
                              pt=sprintf "Todas as janelas · %d" count;
                              it=sprintf "Tutte le finestre · %d" count;
                              ru=sprintf "Все окна · %d" count;
                              hi=sprintf "सभी विंडो · %d" count;
                              id=sprintf "Semua jendela · %d" count;
                              vi=sprintf "Tất cả cửa sổ · %d" count;
                              tr=sprintf "Tüm pencereler · %d" count;
                              pl=sprintf "Wszystkie okna · %d" count;
                              nl=sprintf "Alle vensters · %d" count;
                              th=sprintf "หน้าต่างทั้งหมด · %d" count;
                              uk=sprintf "Усі вікна · %d" count;
                              ja=sprintf "すべてのウィンドウ · %d" count; ar=sprintf "كل النوافذ · %d" count; ko=sprintf "모든 창 · %d" count } |> inlineLoc
        /// The palette's other pages, beside the windows.
        let actions = loc "TabSearch.actions"
        let groups = loc "TabSearch.groups"
        let actionPrompt = loc "TabSearch.actionPrompt"
        let groupPrompt = loc "TabSearch.groupPrompt"
        let choicePrompt = loc "TabSearch.choicePrompt"
        let noActions = loc "TabSearch.noActions"
        let noGroups = loc "TabSearch.noGroups"
        let noOpenGroups = loc "TabSearch.noOpenGroups"
        let noChoices = loc "TabSearch.noChoices"
        /// Asking for a size: the hint in the box, the line under it, and why a value is refused.
        let numberPrompt low high = { en=sprintf "A number from %d to %d" low high; zh=sprintf "输入 %d 到 %d 之间的数字" low high; zhHant=sprintf "介於 %d 和 %d 之間的數字" low high;
                                      es=sprintf "Un número entre %d y %d" low high;
                                      fr=sprintf "Un nombre entre %d et %d" low high;
                                      de=sprintf "Eine Zahl zwischen %d und %d" low high;
                                      pt=sprintf "Um número de %d a %d" low high;
                                      it=sprintf "Un numero tra %d e %d" low high;
                                      ru=sprintf "Число от %d до %d" low high;
                                      hi=sprintf "%d से %d के बीच कोई संख्या" low high;
                                      id=sprintf "Angka dari %d hingga %d" low high;
                                      vi=sprintf "Một số từ %d đến %d" low high;
                                      tr=sprintf "%d ile %d arasında bir sayı" low high;
                                      pl=sprintf "Liczba od %d do %d" low high;
                                      nl=sprintf "Een getal van %d tot %d" low high;
                                      th=sprintf "ตัวเลขตั้งแต่ %d ถึง %d" low high;
                                      uk=sprintf "Число від %d до %d" low high;
                                      ja=sprintf "%d～%d の数値" low high; ar=sprintf "عدد من %d إلى %d" low high; ko=sprintf "%d~%d 사이의 숫자" low high } |> inlineLoc
        let colorRefused = loc "TabSearch.colorRefused"
        let numberRefused low high ={ en=sprintf "Type a whole number from %d to %d." low high; zh=sprintf "请输入 %d 到 %d 之间的整数。" low high; zhHant=sprintf "請輸入 %d 到 %d 之間的整數。" low high;
                                      es=sprintf "Escribe un número entero entre %d y %d." low high;
                                      fr=sprintf "Saisissez un entier compris entre %d et %d." low high;
                                      de=sprintf "Eine ganze Zahl zwischen %d und %d eingeben." low high;
                                      pt=sprintf "Digite um número inteiro de %d a %d." low high;
                                      it=sprintf "Inserisci un numero intero tra %d e %d." low high;
                                      ru=sprintf "Введите целое число от %d до %d." low high;
                                      hi=sprintf "%d से %d के बीच कोई पूर्णांक लिखें।" low high;
                                      id=sprintf "Masukkan bilangan bulat dari %d hingga %d." low high;
                                      vi=sprintf "Nhập số nguyên từ %d đến %d." low high;
                                      tr=sprintf "%d ile %d arasında bir tam sayı yazın." low high;
                                      pl=sprintf "Wpisz liczbę całkowitą od %d do %d." low high;
                                      nl=sprintf "Typ een geheel getal van %d tot %d." low high;
                                      th=sprintf "ป้อนจำนวนเต็มตั้งแต่ %d ถึง %d" low high;
                                      uk=sprintf "Введіть ціле число від %d до %d." low high;
                                      ja=sprintf "%d～%d の整数を入力してください。" low high; ar=sprintf "اكتب عددًا صحيحًا من %d إلى %d." low high; ko=sprintf "%d~%d 사이의 정수를 입력하세요." low high } |> inlineLoc
        /// Beside the Alt+Enter key cap on the commands page.
        let setShortcut = loc "TabSearch.setShortcut"
        /// Beside a workspace or a group: how many windows it holds.
        let windows count = GroupEditor.windows count
        /// Beside a setting that is on or off.
        let on = loc "TabSearch.on"
        let off = loc "TabSearch.off"

    /// Assignable keyboard shortcuts from Microsoft's Windows 10 and 11 reference.
    module WindowsShortcuts =
        open System.Windows.Forms

        let common = loc "WindowsShortcuts.common"
        let screenOcr = loc "WindowsShortcuts.screenOcr"
        let find = loc "WindowsShortcuts.find"
        let private key chord text = false,chord,text
        let private win chord text = true,chord,text

        let maximizeWindow = loc "WindowsShortcuts.maximizeWindow"
        let restoreOrMinimize = loc "WindowsShortcuts.restoreOrMinimize"
        let moveMonitorRight = loc "WindowsShortcuts.moveMonitorRight"
        let moveMonitorLeft = loc "WindowsShortcuts.moveMonitorLeft"
        let groups =
            [|
                loc "WindowsShortcuts.groups.0", [|
                    key Keys.LWin (loc "WindowsShortcuts.groups.1")
                    key (Keys.Control ||| Keys.Escape)
                        (loc "WindowsShortcuts.groups.2")
                    key (Keys.Alt ||| Keys.Escape)
                        (loc "WindowsShortcuts.groups.3")
                    key (Keys.Alt ||| Keys.F4)
                        (loc "WindowsShortcuts.groups.4")
                    key (Keys.Alt ||| Keys.Space)
                        (loc "WindowsShortcuts.groups.5")
                    key (Keys.Control ||| Keys.Alt ||| Keys.Tab)
                        (loc "WindowsShortcuts.groups.6")
                    key (Keys.Alt ||| Keys.Left)
                        (loc "WindowsShortcuts.groups.7")
                    key (Keys.Alt ||| Keys.Right)
                        (loc "WindowsShortcuts.groups.8")
                    key (Keys.Alt ||| Keys.PageUp)
                        (loc "WindowsShortcuts.groups.9")
                    key (Keys.Alt ||| Keys.PageDown)
                        (loc "WindowsShortcuts.groups.10")
                    key (Keys.Alt ||| Keys.PrintScreen)
                        (loc "WindowsShortcuts.groups.11")
                    key Keys.PrintScreen
                        (loc "WindowsShortcuts.groups.12")
                    key (Keys.Alt ||| Keys.A)
                        (loc "WindowsShortcuts.groups.13")
                    key (Keys.Control ||| Keys.Alt ||| Keys.Insert)
                        (loc "WindowsShortcuts.groups.14")
                    key (Keys.Control ||| Keys.F4)
                        (loc "WindowsShortcuts.groups.15")
                    key (Keys.Control ||| Keys.F5)
                        (loc "WindowsShortcuts.groups.16")
                    key (Keys.Control ||| Keys.R)
                        (loc "WindowsShortcuts.groups.17")
                    key Keys.F5 (loc "WindowsShortcuts.groups.18")
                    key Keys.Escape (loc "WindowsShortcuts.groups.19")
                    key Keys.F6 (loc "WindowsShortcuts.groups.20")
                    key Keys.F10 (loc "WindowsShortcuts.groups.21")
                    key (Keys.Control ||| Keys.ShiftKey)
                        (loc "WindowsShortcuts.groups.22")
                    key (Keys.Control ||| Keys.Space)
                        (loc "WindowsShortcuts.groups.23")
                    win Keys.A (loc "WindowsShortcuts.groups.24")
                    win (Keys.Shift ||| Keys.A)
                        (loc "WindowsShortcuts.groups.25")
                    win (Keys.Alt ||| Keys.B)
                        (loc "WindowsShortcuts.groups.26")
                    win Keys.C (loc "WindowsShortcuts.groups.27")
                    win (Keys.Alt ||| Keys.D)
                        (loc "WindowsShortcuts.groups.28")
                    win (Keys.Alt ||| Keys.Down)
                        (loc "WindowsShortcuts.groups.29")
                    win (Keys.Alt ||| Keys.Up)
                        (loc "WindowsShortcuts.groups.30")
                    win (Keys.Alt ||| Keys.H)
                        (loc "WindowsShortcuts.groups.31")
                    win (Keys.Alt ||| Keys.K)
                        (loc "WindowsShortcuts.groups.32")
                    win Keys.Oemcomma
                        (loc "WindowsShortcuts.groups.33")
                    win (Keys.Control ||| Keys.C)
                        (loc "WindowsShortcuts.groups.34")
                    win (Keys.Control ||| Keys.Enter)
                        (loc "WindowsShortcuts.groups.35")
                    win (Keys.Control ||| Keys.F)
                        (loc "WindowsShortcuts.groups.36")
                    win (Keys.Control ||| Keys.Q)
                        (loc "WindowsShortcuts.groups.37")
                    win (Keys.Control ||| Keys.Shift ||| Keys.B)
                        (loc "WindowsShortcuts.groups.38")
                    win (Keys.Control ||| Keys.Space)
                        (loc "WindowsShortcuts.groups.39")
                    win (Keys.Control ||| Keys.V)
                        (loc "WindowsShortcuts.groups.40")
                    true,Keys.Down,restoreOrMinimize
                    win Keys.Escape (loc "WindowsShortcuts.groups.41")
                    win Keys.F (loc "WindowsShortcuts.groups.42")
                    win Keys.OemQuestion
                        (loc "WindowsShortcuts.groups.43")
                    win Keys.G (loc "WindowsShortcuts.groups.44")
                    win Keys.H (loc "WindowsShortcuts.groups.45")
                    win Keys.Home (loc "WindowsShortcuts.groups.46")
                    win Keys.J (loc "WindowsShortcuts.groups.47")
                    win Keys.K (loc "WindowsShortcuts.groups.48")
                    win Keys.L (loc "WindowsShortcuts.groups.49")
                    win Keys.M (loc "WindowsShortcuts.groups.50")
                    win Keys.OemMinus
                        (loc "WindowsShortcuts.groups.51")
                    win Keys.N (loc "WindowsShortcuts.groups.52")
                    win Keys.O (loc "WindowsShortcuts.groups.53")
                    win Keys.P (loc "WindowsShortcuts.groups.54")
                    win Keys.Pause (loc "WindowsShortcuts.groups.55")
                    win Keys.OemPeriod
                        (loc "WindowsShortcuts.groups.56")
                    win Keys.OemSemicolon
                        (loc "WindowsShortcuts.groups.57")
                    win Keys.Oemplus
                        (loc "WindowsShortcuts.groups.58")
                    win Keys.PrintScreen
                        (loc "WindowsShortcuts.groups.59")
                    win Keys.Q (loc "WindowsShortcuts.groups.60")
                    win (Keys.Shift ||| Keys.Down)
                        (loc "WindowsShortcuts.groups.61")
                    win (Keys.Shift ||| Keys.Enter)
                        (loc "WindowsShortcuts.groups.62")
                    true,(Keys.Shift ||| Keys.Left),moveMonitorLeft
                    true,(Keys.Shift ||| Keys.Right),moveMonitorRight
                    win (Keys.Shift ||| Keys.M)
                        (loc "WindowsShortcuts.groups.63")
                    win (Keys.Shift ||| Keys.R)
                        (loc "WindowsShortcuts.groups.64")
                    win (Keys.Shift ||| Keys.T)
                        (loc "WindowsShortcuts.groups.65")
                    win (Keys.Shift ||| Keys.Space)
                        (loc "WindowsShortcuts.groups.66")
                    win (Keys.Shift ||| Keys.Up)
                        (loc "WindowsShortcuts.groups.67")
                    win (Keys.Shift ||| Keys.V)
                        (loc "WindowsShortcuts.groups.68")
                    win Keys.Space (loc "WindowsShortcuts.groups.69")
                    win Keys.U (loc "WindowsShortcuts.groups.70")
                    true,Keys.Up,maximizeWindow
                    win Keys.W (loc "WindowsShortcuts.groups.71")
                    win Keys.X (loc "WindowsShortcuts.groups.72")
                    win Keys.Y (loc "WindowsShortcuts.groups.73")
                    win Keys.Z (loc "WindowsShortcuts.groups.74")
                |]
                loc "WindowsShortcuts.groups.75", [|
                    key Keys.Back (loc "WindowsShortcuts.groups.76")
                    key Keys.Delete (loc "WindowsShortcuts.groups.77")
                    key (Keys.Control ||| Keys.A)
                        (loc "WindowsShortcuts.groups.78")
                    key (Keys.Control ||| Keys.B)
                        (loc "WindowsShortcuts.groups.79")
                    key (Keys.Control ||| Keys.I)
                        (loc "WindowsShortcuts.groups.80")
                    key (Keys.Control ||| Keys.U)
                        (loc "WindowsShortcuts.groups.81")
                    key (Keys.Control ||| Keys.Back)
                        (loc "WindowsShortcuts.groups.82")
                    key (Keys.Control ||| Keys.Delete)
                        (loc "WindowsShortcuts.groups.83")
                    key (Keys.Control ||| Keys.Left)
                        (loc "WindowsShortcuts.groups.84")
                    key (Keys.Control ||| Keys.Right)
                        (loc "WindowsShortcuts.groups.85")
                    key (Keys.Control ||| Keys.Down)
                        (loc "WindowsShortcuts.groups.86")
                    key (Keys.Control ||| Keys.Up)
                        (loc "WindowsShortcuts.groups.87")
                    key (Keys.Control ||| Keys.Home)
                        (loc "WindowsShortcuts.groups.88")
                    key (Keys.Control ||| Keys.End)
                        (loc "WindowsShortcuts.groups.89")
                    key (Keys.Control ||| Keys.F)
                        (loc "WindowsShortcuts.groups.90")
                    key (Keys.Control ||| Keys.H)
                        (loc "WindowsShortcuts.groups.91")
                    key (Keys.Control ||| Keys.Shift ||| Keys.V)
                        (loc "WindowsShortcuts.groups.92")
                    key (Keys.Control ||| Keys.Insert)
                        (loc "WindowsShortcuts.groups.93")
                    key (Keys.Shift ||| Keys.Insert)
                        (loc "WindowsShortcuts.groups.94")
                    key (Keys.Control ||| Keys.X)
                        (loc "WindowsShortcuts.groups.95")
                    key (Keys.Control ||| Keys.Y)
                        (loc "WindowsShortcuts.groups.96")
                    key Keys.Down (loc "WindowsShortcuts.groups.97")
                    key Keys.Up (loc "WindowsShortcuts.groups.98")
                    key Keys.Left (loc "WindowsShortcuts.groups.99")
                    key Keys.Right (loc "WindowsShortcuts.groups.100")
                    key Keys.Home (loc "WindowsShortcuts.groups.101")
                    key Keys.End (loc "WindowsShortcuts.groups.102")
                    key Keys.PageDown
                        (loc "WindowsShortcuts.groups.103")
                    key Keys.PageUp (loc "WindowsShortcuts.groups.104")
                    key Keys.Tab (loc "WindowsShortcuts.groups.105")
                    key (Keys.Control ||| Keys.Shift ||| Keys.Down)
                        (loc "WindowsShortcuts.groups.106")
                    key (Keys.Control ||| Keys.Shift ||| Keys.Up)
                        (loc "WindowsShortcuts.groups.107")
                    key (Keys.Control ||| Keys.Shift ||| Keys.End)
                        (loc "WindowsShortcuts.groups.108")
                    key (Keys.Control ||| Keys.Shift ||| Keys.Home)
                        (loc "WindowsShortcuts.groups.109")
                    key (Keys.Control ||| Keys.Shift ||| Keys.Left)
                        (loc "WindowsShortcuts.groups.110")
                    key (Keys.Control ||| Keys.Shift ||| Keys.Right)
                        (loc "WindowsShortcuts.groups.111")
                    key (Keys.Shift ||| Keys.Down)
                        (loc "WindowsShortcuts.groups.112")
                    key (Keys.Shift ||| Keys.Up)
                        (loc "WindowsShortcuts.groups.113")
                    key (Keys.Shift ||| Keys.End)
                        (loc "WindowsShortcuts.groups.114")
                    key (Keys.Shift ||| Keys.Home)
                        (loc "WindowsShortcuts.groups.115")
                    key (Keys.Shift ||| Keys.Left)
                        (loc "WindowsShortcuts.groups.116")
                    key (Keys.Shift ||| Keys.Right)
                        (loc "WindowsShortcuts.groups.117")
                    key (Keys.Shift ||| Keys.PageDown)
                        (loc "WindowsShortcuts.groups.118")
                    key (Keys.Shift ||| Keys.PageUp)
                        (loc "WindowsShortcuts.groups.119")
                |]
                loc "WindowsShortcuts.groups.120", [|
                    key (Keys.Alt ||| Keys.D)
                        (loc "WindowsShortcuts.groups.121")
                    key (Keys.Control ||| Keys.L)
                        (loc "WindowsShortcuts.groups.122")
                    key (Keys.Alt ||| Keys.Enter)
                        (loc "WindowsShortcuts.groups.123")
                    key (Keys.Alt ||| Keys.Left)
                        (loc "WindowsShortcuts.groups.124")
                    key Keys.Back (loc "WindowsShortcuts.groups.125")
                    key (Keys.Alt ||| Keys.Right)
                        (loc "WindowsShortcuts.groups.126")
                    key (Keys.Alt ||| Keys.Up)
                        (loc "WindowsShortcuts.groups.127")
                    key (Keys.Alt ||| Keys.P)
                        (loc "WindowsShortcuts.groups.128")
                    key (Keys.Alt ||| Keys.Shift ||| Keys.P)
                        (loc "WindowsShortcuts.groups.129")
                    key (Keys.Control ||| Keys.D)
                        (loc "WindowsShortcuts.groups.130")
                    key Keys.Delete (loc "WindowsShortcuts.groups.131")
                    key (Keys.Shift ||| Keys.Delete)
                        (loc "WindowsShortcuts.groups.132")
                    key (Keys.Control ||| Keys.E)
                        (loc "WindowsShortcuts.groups.133")
                    key (Keys.Control ||| Keys.F)
                        (loc "WindowsShortcuts.groups.134")
                    key Keys.F3 (loc "WindowsShortcuts.groups.135")
                    key (Keys.Control ||| Keys.N)
                        (loc "WindowsShortcuts.groups.136")
                    key (Keys.Control ||| Keys.Add)
                        (loc "WindowsShortcuts.groups.137")
                    key (Keys.Control ||| Keys.Shift ||| Keys.E)
                        (loc "WindowsShortcuts.groups.138")
                    key (Keys.Control ||| Keys.Shift ||| Keys.N)
                        (loc "WindowsShortcuts.groups.139")
                    key (Keys.Control ||| Keys.Shift ||| Keys.Tab)
                        (loc "WindowsShortcuts.groups.140")
                    key (Keys.Control ||| Keys.T)
                        (loc "WindowsShortcuts.groups.141")
                    key (Keys.Control ||| Keys.W)
                        (loc "WindowsShortcuts.groups.142")
                    key (Keys.Control ||| Keys.Tab)
                        (loc "WindowsShortcuts.groups.143")
                    key Keys.End (loc "WindowsShortcuts.groups.144")
                    key Keys.Home (loc "WindowsShortcuts.groups.145")
                    key Keys.F2 (loc "WindowsShortcuts.groups.146")
                    key Keys.F4 (loc "WindowsShortcuts.groups.147")
                    key Keys.F5 (loc "WindowsShortcuts.groups.148")
                    key Keys.F6 (loc "WindowsShortcuts.groups.149")
                    key Keys.F11 (loc "WindowsShortcuts.groups.150")
                    key Keys.Left (loc "WindowsShortcuts.groups.151")
                    key Keys.Right (loc "WindowsShortcuts.groups.152")
                    for direction in [Keys.Left; Keys.Right; Keys.Up; Keys.Down] do
                        key (Keys.Shift ||| direction)
                            (loc "WindowsShortcuts.groups.153")
                    for direction in [Keys.Left; Keys.Right; Keys.Up; Keys.Down] do
                        key (Keys.Control ||| direction)
                            (loc "WindowsShortcuts.groups.154")
                    key (Keys.Shift ||| Keys.F10)
                        (loc "WindowsShortcuts.groups.155")
                    key Keys.Multiply
                        (loc "WindowsShortcuts.groups.156")
                    key Keys.Add (loc "WindowsShortcuts.groups.157")
                    key Keys.Subtract
                        (loc "WindowsShortcuts.groups.158")
                    for number in 1..9 do
                        key (Keys.Control ||| enum<Keys>(int Keys.D0 + number))
                            ({ en= $"Switch to tab {number}"; zh= $"切换到第 {number} 个标签页"; zhHant= $"切換到第 {number} 個分頁"; es= $"Ir a la pestaña {number}";
                               fr= $"Passer à l’onglet {number}"; de= $"Zu Tab {number} wechseln"; pt= $"Ir para a aba {number}";
                               it= $"Passa alla scheda {number}"; ru= $"Перейти на вкладку {number}"; hi= $"टैब {number} पर जाएँ";
                               id= $"Beralih ke tab {number}"; vi= $"Chuyển đến thẻ {number}"; tr= $"{number}. sekmeye geç";
                               pl= $"Przejdź do karty {number}"; nl= $"Naar tabblad {number}"; th= $"ไปที่แท็บ {number}";
                               uk= $"Перейти до вкладки {number}"; ja= $"{number} 番目のタブに切り替える"; ko= $"{number}번째 탭으로 전환";
                               ar= $"التبديل إلى علامة التبويب {number}" } |> inlineLoc)
                    for number in 1..9 do
                        key (Keys.Control ||| Keys.Shift ||| enum<Keys>(int Keys.D0 + number))
                            ({ en= $"Use folder view {number}"; zh= $"使用文件夹视图 {number}"; zhHant= $"使用資料夾檢視 {number}";
                               es= $"Usar la vista de carpeta {number}"; fr= $"Utiliser l’affichage de dossier {number}";
                               de= $"Ordneransicht {number} verwenden"; pt= $"Usar o modo de exibição de pasta {number}";
                               it= $"Usa la visualizzazione cartella {number}"; ru= $"Выбрать вид папки {number}";
                               hi= $"फ़ोल्डर दृश्य {number} चुनें"; id= $"Gunakan tampilan folder {number}"; vi= $"Dùng chế độ xem thư mục {number}";
                               tr= $"{number}. klasör görünümünü kullan"; pl= $"Użyj widoku folderu {number}"; nl= $"Mapweergave {number} gebruiken";
                               th= $"ใช้มุมมองโฟลเดอร์แบบที่ {number}"; uk= $"Вибрати подання папки {number}"; ja= $"フォルダーの表示形式を {number} 番に切り替える";
                               ko= $"폴더 보기 방식 {number}번 사용"; ar= $"استخدام طريقة عرض المجلد {number}" } |> inlineLoc)
                |]
                loc "WindowsShortcuts.groups.159", [|
                    win (Keys.Control ||| Keys.D)
                        (loc "WindowsShortcuts.groups.160")
                    win (Keys.Control ||| Keys.Right)
                        (loc "WindowsShortcuts.groups.161")
                    win (Keys.Control ||| Keys.Left)
                        (loc "WindowsShortcuts.groups.162")
                    win (Keys.Control ||| Keys.F4)
                        (loc "WindowsShortcuts.groups.163")
                |]
                loc "WindowsShortcuts.groups.164", [|
                    win Keys.B (loc "WindowsShortcuts.groups.165")
                    win Keys.T (loc "WindowsShortcuts.groups.166")
                    win (Keys.Shift ||| Keys.T)
                        (loc "WindowsShortcuts.groups.167")
                    win (Keys.Alt ||| Keys.Enter)
                        (loc "WindowsShortcuts.groups.168")
                    for direction in [Keys.Left; Keys.Right; Keys.Up; Keys.Down] do
                        key (Keys.Alt ||| Keys.Shift ||| direction)
                            (loc "WindowsShortcuts.groups.169")
                    for number in 1..10 do
                        win (enum<Keys>(int Keys.D0 + number % 10))
                            ({ en= $"Open or switch to taskbar app {number}"; zh= $"打开或切换到任务栏第 {number} 个应用"; zhHant= $"開啟工作列上的第 {number} 個應用程式或切換至該程式";
                               es= $"Abrir la aplicación {number} de la barra de tareas o cambiar a ella";
                               fr= $"Ouvrir l’application n° {number} de la barre des tâches ou y accéder";
                               de= $"App an Position {number} der Taskleiste öffnen oder zu ihr wechseln";
                               pt= $"Abrir o aplicativo na posição {number} da barra de tarefas ou alternar para ele";
                               it= $"Apri l’app in posizione {number} sulla barra delle applicazioni o passa a essa";
                               ru= $"Открыть приложение № {number} на панели задач или переключиться на него";
                               hi= $"टास्कबार पर स्थान {number} का ऐप खोलें या उस पर स्विच करें"; id= $"Buka atau beralih ke aplikasi nomor {number} di taskbar";
                               vi= $"Mở hoặc chuyển đến ứng dụng thứ {number} trên thanh tác vụ"; tr= $"Görev çubuğundaki {number}. uygulamayı aç veya bu uygulamaya geç";
                               pl= $"Otwórz aplikację na pozycji {number} na pasku zadań lub przełącz się do niej";
                               nl= $"App {number} op de taakbalk openen of ernaar overschakelen"; th= $"เปิดหรือสลับไปยังแอปลำดับที่ {number} บนแถบงาน";
                               uk= $"Відкрити програму № {number} на панелі завдань або перемкнутися на неї"; ja= $"タスクバーの {number} 番目のアプリを開くか、そのアプリに切り替える";
                               ko= $"작업 표시줄의 {number}번째 앱 열기 또는 해당 앱으로 전환"; ar= $"فتح التطبيق رقم {number} على شريط المهام أو التبديل إليه" } |> inlineLoc)
                    for number in 1..10 do
                        win (Keys.Shift ||| enum<Keys>(int Keys.D0 + number % 10))
                            ({ en= $"Start another instance of taskbar app {number}"; zh= $"为任务栏第 {number} 个应用启动新实例"; zhHant= $"為工作列上的第 {number} 個應用程式啟動新執行個體";
                               es= $"Iniciar otra instancia de la aplicación {number} de la barra de tareas";
                               fr= $"Lancer une autre instance de l’application n° {number} de la barre des tâches";
                               de= $"Weitere Instanz der App an Position {number} der Taskleiste starten";
                               pt= $"Iniciar outra instância do aplicativo na posição {number} da barra de tarefas";
                               it= $"Avvia un’altra istanza dell’app in posizione {number} sulla barra delle applicazioni";
                               ru= $"Запустить ещё один экземпляр приложения № {number} на панели задач"; hi= $"टास्कबार पर स्थान {number} वाले ऐप की एक और प्रति चलाएँ";
                               id= $"Jalankan instans lain dari aplikasi nomor {number} di taskbar"; vi= $"Mở thêm một phiên của ứng dụng thứ {number} trên thanh tác vụ";
                               tr= $"Görev çubuğundaki {number}. uygulamanın yeni bir örneğini başlat";
                               pl= $"Uruchom kolejne wystąpienie aplikacji na pozycji {number} na pasku zadań";
                               nl= $"Een extra exemplaar van app {number} op de taakbalk starten"; th= $"เปิดแอปลำดับที่ {number} บนแถบงานอีกหนึ่งอินสแตนซ์";
                               uk= $"Запустити ще один екземпляр програми № {number} на панелі завдань"; ja= $"タスクバーの {number} 番目のアプリをもう1つ起動";
                               ko= $"작업 표시줄의 {number}번째 앱을 새 인스턴스로 실행"; ar= $"تشغيل مثيل آخر للتطبيق رقم {number} على شريط المهام" } |> inlineLoc)
                    for number in 1..10 do
                        win (Keys.Control ||| enum<Keys>(int Keys.D0 + number % 10))
                            ({ en= $"Last active window of taskbar app {number}"; zh= $"切换到任务栏第 {number} 个应用上次使用的窗口";
                               zhHant= $"切換至工作列上第 {number} 個應用程式上次使用的視窗"; es= $"Ir a la última ventana activa de la aplicación {number} de la barra de tareas";
                               fr= $"Revenir à la dernière fenêtre active de l’application n° {number} de la barre des tâches";
                               de= $"Zum zuletzt aktiven Fenster der App an Position {number} der Taskleiste wechseln";
                               pt= $"Ir para a última janela ativa do aplicativo na posição {number} da barra de tarefas";
                               it= $"Passa all’ultima finestra attiva dell’app in posizione {number} sulla barra delle applicazioni";
                               ru= $"Перейти к последнему активному окну приложения № {number} на панели задач"; hi= $"टास्कबार पर स्थान {number} वाले ऐप की पिछली सक्रिय विंडो पर जाएँ";
                               id= $"Beralih ke jendela yang terakhir aktif dari aplikasi nomor {number} di taskbar";
                               vi= $"Chuyển đến cửa sổ hoạt động gần nhất của ứng dụng thứ {number} trên thanh tác vụ";
                               tr= $"Görev çubuğundaki {number}. uygulamanın son etkin penceresine geç"; pl= $"Przejdź do ostatnio aktywnego okna aplikacji na pozycji {number} na pasku zadań";
                               nl= $"Naar het laatst actieve venster van app {number} op de taakbalk gaan";
                               th= $"สลับไปยังหน้าต่างที่ใช้งานล่าสุดของแอปลำดับที่ {number} บนแถบงาน";
                               uk= $"Перейти до останнього активного вікна програми № {number} на панелі завдань"; ja= $"タスクバーの {number} 番目のアプリで最後に使ったウィンドウに切り替える";
                               ko= $"작업 표시줄의 {number}번째 앱에서 마지막으로 사용한 창으로 전환"; ar= $"التبديل إلى آخر نافذة نشطة للتطبيق رقم {number} على شريط المهام" } |> inlineLoc)
                    for number in 1..10 do
                        win (Keys.Alt ||| enum<Keys>(int Keys.D0 + number % 10))
                            ({ en= $"Jump list for taskbar app {number}"; zh= $"打开任务栏第 {number} 个应用的跳转列表"; zhHant= $"開啟工作列上第 {number} 個應用程式的捷徑清單";
                               es= $"Abrir la lista de accesos directos de la aplicación {number} de la barra de tareas";
                               fr= $"Ouvrir la liste de raccourcis de l’application n° {number} de la barre des tâches";
                               de= $"Sprungliste der App an Position {number} der Taskleiste öffnen"; pt= $"Abrir a lista de atalhos do aplicativo na posição {number} da barra de tarefas";
                               it= $"Apri la Jump List dell’app in posizione {number} sulla barra delle applicazioni";
                               ru= $"Открыть список переходов приложения № {number} на панели задач"; hi= $"टास्कबार पर स्थान {number} वाले ऐप की जंप सूची खोलें";
                               id= $"Buka daftar lompat aplikasi nomor {number} di taskbar"; vi= $"Mở danh sách nhảy của ứng dụng thứ {number} trên thanh tác vụ";
                               tr= $"Görev çubuğundaki {number}. uygulamanın atlama listesini aç"; pl= $"Otwórz listę szybkiego dostępu aplikacji na pozycji {number} na pasku zadań";
                               nl= $"Jumplist van app {number} op de taakbalk openen"; th= $"เปิดรายการทางลัดของแอปลำดับที่ {number} บนแถบงาน";
                               uk= $"Відкрити список переходів програми № {number} на панелі завдань"; ja= $"タスクバーの {number} 番目のアプリのジャンプ リストを開く";
                               ko= $"작업 표시줄의 {number}번째 앱 점프 목록 열기"; ar= $"فتح قائمة الانتقال للتطبيق رقم {number} على شريط المهام" } |> inlineLoc)
                    for number in 1..10 do
                        win (Keys.Control ||| Keys.Shift ||| enum<Keys>(int Keys.D0 + number % 10))
                            ({ en= $"Start a new elevated instance of taskbar app {number}"; zh= $"以管理员身份启动任务栏第 {number} 个应用的新实例";
                               zhHant= $"以系統管理員身分啟動工作列上第 {number} 個應用程式的新執行個體"; es= $"Iniciar como administrador una nueva instancia de la aplicación {number} de la barra de tareas";
                               fr= $"Lancer une nouvelle instance de l’application n° {number} de la barre des tâches en tant qu’administrateur";
                               de= $"Neue Instanz der App an Position {number} der Taskleiste als Administrator starten";
                               pt= $"Iniciar como administrador uma nova instância do aplicativo na posição {number} da barra de tarefas";
                               it= $"Avvia come amministratore una nuova istanza dell’app in posizione {number} sulla barra delle applicazioni";
                               ru= $"Запустить новый экземпляр приложения № {number} на панели задач от имени администратора";
                               hi= $"टास्कबार पर स्थान {number} वाले ऐप की नई प्रति व्यवस्थापक के रूप में चलाएँ"; id= $"Jalankan instans baru aplikasi nomor {number} di taskbar sebagai administrator";
                               vi= $"Mở phiên mới của ứng dụng thứ {number} trên thanh tác vụ với quyền quản trị viên";
                               tr= $"Görev çubuğundaki {number}. uygulamanın yeni bir örneğini yönetici olarak başlat";
                               pl= $"Uruchom jako administrator nowe wystąpienie aplikacji na pozycji {number} na pasku zadań"; nl= $"Nieuw exemplaar van app {number} op de taakbalk als administrator starten";
                               th= $"เปิดแอปลำดับที่ {number} บนแถบงานในอินสแตนซ์ใหม่ในฐานะผู้ดูแลระบบ"; uk= $"Запустити новий екземпляр програми № {number} на панелі завдань від імені адміністратора";
                               ja= $"タスクバーの {number} 番目のアプリを管理者として新たに起動"; ko= $"작업 표시줄의 {number}번째 앱을 관리자 권한으로 새 인스턴스에서 실행"; ar= $"تشغيل مثيل جديد للتطبيق رقم {number} على شريط المهام كمسؤول" } |> inlineLoc)
                |]
                loc "WindowsShortcuts.groups.170", [|
                    key (Keys.Control ||| Keys.C)
                        (loc "WindowsShortcuts.groups.171")
                    key (Keys.Control ||| Keys.Insert)
                        (loc "WindowsShortcuts.groups.172")
                    key (Keys.Control ||| Keys.V)
                        (loc "WindowsShortcuts.groups.173")
                    key (Keys.Shift ||| Keys.Insert)
                        (loc "WindowsShortcuts.groups.174")
                    key (Keys.Control ||| Keys.M)
                        (loc "WindowsShortcuts.groups.175")
                    for direction in [Keys.Left; Keys.Right; Keys.Up; Keys.Down] do
                        key (Keys.Alt ||| direction)
                            (loc "WindowsShortcuts.groups.176")
                    for direction in [Keys.Left; Keys.Right; Keys.Up; Keys.Down] do
                        key direction
                            (loc "WindowsShortcuts.groups.177")
                    key Keys.PageUp (loc "WindowsShortcuts.groups.178")
                    key Keys.PageDown
                        (loc "WindowsShortcuts.groups.179")
                    key (Keys.Control ||| Keys.Home)
                        (loc "WindowsShortcuts.groups.180")
                    key (Keys.Control ||| Keys.End)
                        (loc "WindowsShortcuts.groups.181")
                    key (Keys.Control ||| Keys.Home)
                        (loc "WindowsShortcuts.groups.182")
                    key (Keys.Control ||| Keys.End)
                        (loc "WindowsShortcuts.groups.183")
                    key (Keys.Control ||| Keys.Up)
                        (loc "WindowsShortcuts.groups.184")
                    key (Keys.Control ||| Keys.Down)
                        (loc "WindowsShortcuts.groups.185")
                    win Keys.OemMinus
                        (loc "WindowsShortcuts.groups.186")
                    win (Keys.Shift ||| Keys.OemMinus)
                        (loc "WindowsShortcuts.groups.187")
                |]
                loc "WindowsShortcuts.groups.188", [|
                    key Keys.Left (loc "WindowsShortcuts.groups.189")
                    key Keys.Right (loc "WindowsShortcuts.groups.190")
                |]
                loc "WindowsShortcuts.groups.191", [|
                    key Keys.F4 (loc "WindowsShortcuts.groups.192")
                    key (Keys.Control ||| Keys.Tab)
                        (loc "WindowsShortcuts.groups.193")
                    key (Keys.Control ||| Keys.Shift ||| Keys.Tab)
                        (loc "WindowsShortcuts.groups.194")
                    for number in 1..9 do
                        key (Keys.Control ||| enum<Keys>(int Keys.D0 + number))
                            ({ en= $"Open dialog tab {number}"; zh= $"打开对话框中的第 {number} 个标签页"; zhHant= $"開啟對話方塊中的第 {number} 個分頁";
                               es= $"Abrir la pestaña {number} del cuadro de diálogo"; fr= $"Ouvrir l’onglet n° {number} de la boîte de dialogue";
                               de= $"Registerkarte {number} im Dialogfeld öffnen"; pt= $"Abrir a guia {number} da caixa de diálogo"; it= $"Apri la scheda {number} della finestra di dialogo";
                               ru= $"Открыть вкладку № {number} диалогового окна"; hi= $"संवाद बॉक्स में टैब {number} खोलें"; id= $"Buka tab {number} di kotak dialog";
                               vi= $"Mở thẻ thứ {number} trong hộp thoại"; tr= $"İletişim kutusundaki {number}. sekmeyi aç"; pl= $"Otwórz kartę nr {number} w oknie dialogowym";
                               nl= $"Tabblad {number} in het dialoogvenster openen"; th= $"เปิดแท็บที่ {number} ในกล่องโต้ตอบ"; uk= $"Відкрити вкладку № {number} у діалоговому вікні";
                               ja= $"ダイアログの {number} 番目のタブを開く"; ko= $"대화 상자의 {number}번째 탭 열기"; ar= $"فتح علامة التبويب رقم {number} في مربع الحوار" } |> inlineLoc)
                    key Keys.Tab (loc "WindowsShortcuts.groups.195")
                    key (Keys.Shift ||| Keys.Tab)
                        (loc "WindowsShortcuts.groups.196")
                    key Keys.Space (loc "WindowsShortcuts.groups.197")
                    key Keys.Back (loc "WindowsShortcuts.groups.198")
                    for direction in [Keys.Left; Keys.Right; Keys.Up; Keys.Down] do
                        key direction
                            (loc "WindowsShortcuts.groups.199")
                    for letter in 'A'..'Z' do
                        key (Keys.Alt ||| enum<Keys>(int letter))
                            ({ en= $"Activate underlined access key {letter}"; zh= $"激活带下划线的访问键 {letter}"; zhHant= $"啟用加底線的便捷鍵 {letter}";
                               es= $"Activar la tecla de acceso subrayada {letter}"; fr= $"Activer la touche d’accès soulignée {letter}";
                               de= $"Unterstrichene Zugriffstaste {letter} aktivieren"; pt= $"Ativar a tecla de acesso sublinhada {letter}";
                               it= $"Attiva il tasto di scelta sottolineato {letter}"; ru= $"Использовать клавишу доступа с подчёркнутой буквой {letter}";
                               hi= $"रेखांकित ऐक्सेस कुंजी {letter} सक्रिय करें"; id= $"Aktifkan tombol akses bergaris bawah {letter}"; vi= $"Kích hoạt phím truy nhập được gạch chân {letter}";
                               tr= $"Altı çizili erişim tuşunu etkinleştir ({letter})"; pl= $"Użyj podkreślonego klawisza dostępu {letter}";
                               nl= $"Onderstreepte toegangstoets {letter} activeren"; th= $"เปิดใช้งานแป้นการเข้าถึงที่ขีดเส้นใต้ {letter}";
                               uk= $"Скористатися клавішею доступу з підкресленою літерою {letter}"; ja= $"下線付きのアクセスキー {letter} を実行"; ko= $"밑줄이 표시된 선택키 {letter} 사용";
                               ar= $"تفعيل مفتاح الوصول المسطّر {letter}" } |> inlineLoc)
                |]
                loc "WindowsShortcuts.groups.200", [|
                    for direction in [Keys.Left; Keys.Right; Keys.Up; Keys.Down] do
                        key direction
                            (loc "WindowsShortcuts.groups.201")
                    key Keys.Back (loc "WindowsShortcuts.groups.202")
                    key Keys.Enter (loc "WindowsShortcuts.groups.203")
                    key Keys.Space (loc "WindowsShortcuts.groups.204")
                    key (Keys.Shift ||| Keys.Tab)
                        (loc "WindowsShortcuts.groups.205")
                    key Keys.Tab (loc "WindowsShortcuts.groups.206")
                |]
                loc "WindowsShortcuts.groups.207", [|
                    win Keys.C (loc "WindowsShortcuts.groups.208")
                    win (Keys.Shift ||| Keys.C)
                        (loc "WindowsShortcuts.groups.209")
                    win (Keys.Control ||| Keys.V)
                        (loc "WindowsShortcuts.groups.210")
                    win Keys.Z (loc "WindowsShortcuts.groups.211")
                    for direction in [Keys.Left; Keys.Right; Keys.Up; Keys.Down] do
                        key (Keys.Alt ||| Keys.Shift ||| direction)
                            (loc "WindowsShortcuts.groups.212")
                    for direction in [Keys.Left; Keys.Right; Keys.Up; Keys.Down] do
                        key (Keys.Control ||| Keys.Shift ||| direction)
                            (loc "WindowsShortcuts.groups.213")
                |]
            |]

    module WindowsCommands =
        let quickAdd = loc "WindowsCommands.quickAdd"
        let find = loc "WindowsCommands.find"
        let private entry target args text = target,args,text
        let groups =
            [| loc "WindowsCommands.groups.0", [|
                   entry "calc.exe" ""
                       (loc "WindowsCommands.groups.1")
                   entry "notepad.exe" ""
                       (loc "WindowsCommands.groups.2")
                   entry "SnippingTool.exe" ""
                       (loc "WindowsCommands.groups.3")
                   entry "mspaint.exe" ""
                       (loc "WindowsCommands.groups.4")
                   entry "charmap.exe" ""
                       (loc "WindowsCommands.groups.5")
                   entry "explorer.exe" ""
                       (loc "WindowsCommands.groups.6")
                   entry "explorer.exe" "shell:Downloads"
                       (loc "WindowsCommands.groups.7")
                   entry "explorer.exe" "shell:RecycleBinFolder"
                       (loc "WindowsCommands.groups.8") |]
               loc "WindowsCommands.groups.9", [|
                   entry "taskmgr.exe" ""
                       (loc "WindowsCommands.groups.10")
                   entry "mstsc.exe" ""
                       (loc "WindowsCommands.groups.11")
                   entry "control.exe" ""
                       (loc "WindowsCommands.groups.12")
                   entry "eventvwr.exe" ""
                       (loc "WindowsCommands.groups.13")
                   entry "sndvol.exe" ""
                       (loc "WindowsCommands.groups.14")
                   entry "resmon.exe" ""
                       (loc "WindowsCommands.groups.15")
                   entry "msinfo32.exe" ""
                       (loc "WindowsCommands.groups.16")
                   entry "magnify.exe" ""
                       (loc "WindowsCommands.groups.17")
                   entry "osk.exe" ""
                       (loc "WindowsCommands.groups.18") |]
               loc "WindowsCommands.groups.19", [|
                   entry "ms-settings:display" ""
                       (loc "WindowsCommands.groups.20")
                   entry "ms-settings:sound" ""
                       (loc "WindowsCommands.groups.21")
                   entry "ms-settings:bluetooth" ""
                       (loc "WindowsCommands.groups.22")
                   entry "ms-settings:network-status" ""
                       (loc "WindowsCommands.groups.23")
                   entry "ms-settings:startupapps" ""
                       (loc "WindowsCommands.groups.24")
                   entry "ms-settings:appsfeatures" ""
                       (loc "WindowsCommands.groups.25")
                   entry "ms-settings:windowsupdate" ""
                       (loc "WindowsCommands.groups.26") |]
               loc "WindowsCommands.groups.27", [|
                   entry "shutdown.exe" "/r /t 0"
                       (loc "WindowsCommands.groups.28")
                   entry "shutdown.exe" "/r /t 60"
                       (loc "WindowsCommands.groups.29")
                   entry "shutdown.exe" "/s /t 0"
                       (loc "WindowsCommands.groups.30")
                   entry "shutdown.exe" "/s /t 60"
                       (loc "WindowsCommands.groups.31")
                   entry "shutdown.exe" "/l"
                       (loc "WindowsCommands.groups.32")
                   entry "shutdown.exe" "/h"
                       (loc "WindowsCommands.groups.33")
                   entry "shutdown.exe" "/a"
                       (loc "WindowsCommands.groups.34") |] |]

    /// The Gestures page, its add-gesture dialog and the note by the pointer.
    module MouseGestures =
        let quickAddShortcut = loc "MouseGestures.quickAddShortcut"
        let clipboardHistory = loc "MouseGestures.clipboardHistory"
        let windowsSettings = loc "MouseGestures.windowsSettings"
        let runDialog = loc "MouseGestures.runDialog"
        let snapLeft = loc "MouseGestures.snapLeft"
        let snapRight = loc "MouseGestures.snapRight"
        let paste = loc "MouseGestures.paste"
        let undo = loc "MouseGestures.undo"
        let showDesktop = loc "MouseGestures.showDesktop"
        let taskManager = loc "MouseGestures.taskManager"
        let taskView = loc "MouseGestures.taskView"
        let edgeOrCorner = loc "MouseGestures.edgeOrCorner"
        let globalMiddleHint = loc "MouseGestures.globalMiddleHint"
        let middleClick = loc "MouseGestures.middleClick"
        let cornerDwell = loc "MouseGestures.cornerDwell"
        let pickScreenPosition = loc "MouseGestures.pickScreenPosition"
        let keyPress = loc "MouseGestures.keyPress"
        let triggerKey = loc "MouseGestures.triggerKey"
        let needTriggerKey = loc "MouseGestures.needTriggerKey"
        let directions = loc "MouseGestures.directions"
        let freehand = loc "MouseGestures.freehand"
        let samplesLabel = loc "MouseGestures.samplesLabel"
        let testGesture = loc "MouseGestures.testGesture"
        let testGestureHeading = LocalizedText.dynamic (fun code -> if code="zh" then "测试手势" else testGesture.forLanguage code)
        let testHint = loc "MouseGestures.testHint"
        let drawSample = loc "MouseGestures.drawSample"
        let sampleSimilarity percent =
            { en=sprintf "%d%% similarity to saved drawings" percent; zh=sprintf "与已保存样本的相似度为 %d%%" percent;
              zhHant=sprintf "與已儲存樣本的相似度為 %d%%" percent; es=sprintf "Similitud con los trazos guardados: %d%%" percent;
              fr=sprintf "Similitude avec les tracés enregistrés: %d%%" percent;
              de=sprintf "Ähnlichkeit mit gespeicherten Zeichnungen: %d%%" percent;
              pt=sprintf "Semelhança com os desenhos salvos: %d%%" percent; it=sprintf "Somiglianza con i disegni salvati: %d%%" percent;
              ru=sprintf "Сходство с сохранёнными рисунками: %d%%" percent; hi=sprintf "सहेजे गए चित्रों से समानता: %d%%" percent;
              id=sprintf "Kemiripan dengan gambar tersimpan: %d%%" percent; vi=sprintf "Độ tương đồng với hình vẽ đã lưu: %d%%" percent;
              tr=sprintf "Kayıtlı çizimlerle benzerlik: %d%%" percent; pl=sprintf "Podobieństwo do zapisanych rysunków: %d%%" percent;
              nl=sprintf "Overeenkomst met opgeslagen tekeningen: %d%%" percent;
              th=sprintf "ความคล้ายกับรูปวาดที่บันทึกไว้: %d%%" percent; uk=sprintf "Схожість зі збереженими малюнками: %d%%" percent;
              ja=sprintf "保存した軌跡との類似度: %d%%" percent; ko=sprintf "저장된 그림과의 유사도: %d%%" percent;
              ar=sprintf "نسبة التشابه مع الرسوم المحفوظة: %d%%" percent } |> inlineLoc
        let currentGesture = loc "MouseGestures.currentGesture"
        let trialMatch = loc "MouseGestures.trialMatch"
        let trialOther = loc "MouseGestures.trialOther"
        let candidateRanking = loc "MouseGestures.candidateRanking"
        let lowMatch minimum = { en=sprintf "No match · need at least %d%%" minimum; zh=sprintf "未匹配 · 相似度需达 %d%%" minimum;
                                 zhHant=sprintf "未找到相符的手勢 · 相似度至少需達 %d%%" minimum; es=sprintf "Sin coincidencia · mínimo: %d%%" minimum;
                                 fr=sprintf "Aucune correspondance · minimum: %d%%" minimum; de=sprintf "Kein Treffer · mindestens: %d%%" minimum;
                                 pt=sprintf "Sem correspondência · mínimo: %d%%" minimum; it=sprintf "Nessuna corrispondenza · minimo: %d%%" minimum;
                                 ru=sprintf "Нет совпадений · минимум: %d%%" minimum; hi=sprintf "मेल नहीं मिला · न्यूनतम: %d%%" minimum;
                                 id=sprintf "Tidak cocok · minimal: %d%%" minimum; vi=sprintf "Không khớp · tối thiểu: %d%%" minimum;
                                 tr=sprintf "Eşleşme yok · en az: %d%%" minimum; pl=sprintf "Brak dopasowania · minimum: %d%%" minimum;
                                 nl=sprintf "Geen overeenkomst · minimaal: %d%%" minimum; th=sprintf "ไม่ตรงกัน · ขั้นต่ำ: %d%%" minimum;
                                 uk=sprintf "Немає збігів · мінімум: %d%%" minimum; ja=sprintf "一致なし · 必要な類似度: %d%%" minimum;
                                 ko=sprintf "일치 없음 · 최소 유사도: %d%%" minimum; ar=sprintf "لا تطابق · الحد الأدنى: %d%%" minimum } |> inlineLoc
        let ambiguousMatch = loc "MouseGestures.ambiguousMatch"
        let trialMiss = loc "MouseGestures.trialMiss"
        let saveAsSample = loc "MouseGestures.saveAsSample"
        let addSample = loc "MouseGestures.addSample"
        let removeSample = loc "MouseGestures.removeSample"
        let similarShape = loc "MouseGestures.similarShape"
        let recordedSamples count =
            if count=1 then loc "MouseGestures.recordedSamples"
            else { en=sprintf "Saved samples (%d)" count; zh=sprintf "已录入的样本（%d）" count; zhHant=sprintf "已記錄的樣本（%d）" count;
                   es=sprintf "Muestras guardadas (%d)" count; fr=sprintf "Exemples enregistrés (%d)" count;
                   de=sprintf "Gespeicherte Muster (%d)" count; pt=sprintf "Amostras salvas (%d)" count;
                   it=sprintf "Esempi salvati (%d)" count; ru=sprintf "Сохранённые образцы (%d)" count; hi=sprintf "सहेजे गए नमूने (%d)" count;
                   id=sprintf "Contoh tersimpan (%d)" count; vi=sprintf "Mẫu đã lưu (%d)" count; tr=sprintf "Kayıtlı örnekler (%d)" count;
                   pl=sprintf "Zapisane wzory (%d)" count; nl=sprintf "Opgeslagen voorbeelden (%d)" count;
                   th=sprintf "ตัวอย่างที่บันทึกไว้ (%d)" count; uk=sprintf "Збережені зразки (%d)" count; ja=sprintf "保存したサンプル (%d)" count;
                   ko=sprintf "저장된 샘플 (%d)" count; ar=sprintf "النماذج المحفوظة (%d)" count } |> inlineLoc
        let validSample = loc "MouseGestures.validSample"
        let scopes = loc "MouseGestures.scopes"
        let everywhere = loc "MouseGestures.everywhere"
        let allApps = loc "MouseGestures.allApps"
        let addApp = loc "MouseGestures.addApp"
        let addAction = loc "MouseGestures.addAction"
        /// The dialog's title when a gesture of the list is opened in it, filled in.
        let editAction = loc "MouseGestures.editAction"
        let gesture = loc "MouseGestures.gesture"
        let action = loc "MouseGestures.action"
        let does = loc "MouseGestures.does"
        let commandKind = loc "MouseGestures.commandKind"
        let shortcutSequence =
            loc "MouseGestures.shortcutSequence"
        let keysKind = loc "MouseGestures.keysKind"
        let runKind = loc "MouseGestures.runKind"
        let overridesEverywhere arrows (action:string) =
            { en=sprintf "In this app, %s overrides the global action “%s”." arrows action; zh=sprintf "在此应用中，%s 执行的是此处指定的动作，取代了全局动作“%s”。" arrows action
              zhHant=sprintf "在此應用程式中，%s 會執行這裡指定的動作，取代全域動作「%s」。" arrows action;
              es=sprintf "En esta aplicación, %s ejecuta otra acción en lugar de la acción global «%s»." arrows action;
              fr=sprintf "Dans cette application, %s déclenche une autre action à la place de l’action globale « %s »." arrows action;
              de=sprintf "In dieser App führt %s eine andere Aktion anstelle der globalen Aktion „%s“ aus." arrows action;
              pt=sprintf "Neste aplicativo, %s executa outra ação no lugar da ação global “%s”." arrows action;
              it=sprintf "In questa app, %s esegue un’altra azione al posto dell’azione globale «%s»." arrows action;
              ru=sprintf "Только в этом приложении для %s назначено другое действие вместо глобального «%s»." arrows action;
              hi=sprintf "सिर्फ़ इस ऐप में %s के लिए ग्लोबल कार्रवाई “%s” की जगह दूसरी कार्रवाई तय है।" arrows action;
              id=sprintf "Di aplikasi ini, %s menjalankan tindakan lain sebagai pengganti tindakan global “%s”." arrows action;
              vi=sprintf "Trong ứng dụng này, %s thực hiện một thao tác khác thay cho thao tác chung “%s”." arrows action;
              tr=sprintf "Yalnızca bu uygulamada %s için “%s” genel eylemi yerine farklı bir eylem kullanılır." arrows action;
              pl=sprintf "W tej aplikacji do %s przypisano inną akcję zamiast akcji globalnej „%s”." arrows action;
              nl=sprintf "In deze app voert %s een andere actie uit in plaats van de algemene actie ‘%s’." arrows action;
              th=sprintf "เฉพาะในแอปนี้ %s จะใช้การดำเนินการอื่นแทนการดำเนินการส่วนกลาง “%s”" arrows action;
              uk=sprintf "Лише в цій програмі для %s призначено іншу дію замість глобальної «%s»." arrows action;
              ja=sprintf "このアプリでのみ、%s には共通のアクション「%s」に代わる操作が割り当てられています。" arrows action; ar=sprintf "في هذا التطبيق فقط، حُدّد لـ %s إجراء آخر بدلًا من الإجراء العام «%s»." arrows action; ko=sprintf "이 앱에서만 %s에 공통 동작 ‘%s’ 대신 다른 동작이 지정되어 있습니다." arrows action } |> inlineLoc
        let removeApp (app:string) = { en=sprintf "Remove %s from the list and delete its gestures" app; zh=sprintf "从列表中移除 %s 并删除为它设置的手势" app; zhHant=sprintf "從清單移除 %s 並刪除為它設定的手勢" app;
                                       es=sprintf "Quitar %s de la lista y eliminar sus gestos" app;
                                       fr=sprintf "Retirer %s de la liste et supprimer ses gestes" app;
                                       de=sprintf "%s aus der Liste entfernen und zugehörige Gesten löschen" app;
                                       pt=sprintf "Remover %s da lista e excluir seus gestos" app;
                                       it=sprintf "Rimuovi %s dall’elenco ed elimina i suoi gesti" app;
                                       ru=sprintf "Убрать %s из списка и удалить жесты этого приложения" app;
                                       hi=sprintf "%s को सूची से हटाएँ और उसके जेस्चर मिटाएँ" app;
                                       id=sprintf "Keluarkan %s dari daftar dan hapus gesturnya" app;
                                       vi=sprintf "Xóa %s khỏi danh sách và xóa các cử chỉ riêng của ứng dụng" app;
                                       tr=sprintf "%s uygulamasını listeden kaldır ve hareketlerini sil" app;
                                       pl=sprintf "Usuń %s z listy i usuń gesty tej aplikacji" app;
                                       nl=sprintf "%s uit de lijst verwijderen en de bijbehorende gebaren wissen" app;
                                       th=sprintf "นำ %s ออกจากรายการและลบท่าทางของแอปนี้" app;
                                       uk=sprintf "Вилучити %s зі списку й видалити жести цієї програми" app;
                                       ja=sprintf "一覧から %s を外し、このアプリ用のジェスチャーを削除" app; ar=sprintf "إزالة %s من القائمة وحذف إيماءاته" app; ko=sprintf "목록에서 %s 앱을 제거하고 해당 앱의 제스처 삭제" app } |> inlineLoc
        let useIn (app:string) = { en=sprintf "Use gestures in %s" app; zh=sprintf "在 %s 中使用手势" app; zhHant=sprintf "在 %s 中使用手勢" app;
                                   es=sprintf "Usar gestos en %s" app;
                                   fr=sprintf "Utiliser les gestes dans %s" app;
                                   de=sprintf "Gesten in %s verwenden" app;
                                   pt=sprintf "Usar gestos em %s" app;
                                   it=sprintf "Usa i gesti in %s" app;
                                   ru=sprintf "Использовать жесты в %s" app;
                                   hi=sprintf "%s में जेस्चर इस्तेमाल करें" app;
                                   id=sprintf "Gunakan gestur di %s" app;
                                   vi=sprintf "Sử dụng cử chỉ trong %s" app;
                                   tr=sprintf "%s içinde hareketleri kullan" app;
                                   pl=sprintf "Używaj gestów w %s" app;
                                   nl=sprintf "Gebaren gebruiken in %s" app;
                                   th=sprintf "ใช้ท่าทางใน %s" app;
                                   uk=sprintf "Використовувати жести в %s" app;
                                   ja=sprintf "%s でジェスチャーを使う" app; ar=sprintf "استخدام الإيماءات في %s" app; ko=sprintf "%s에서 제스처 사용" app } |> inlineLoc
        let resetEverywhere = loc "MouseGestures.resetEverywhere"
        let resetApp = loc "MouseGestures.resetApp"
        let legend = loc "MouseGestures.legend"
        let targetWindow = loc "MouseGestures.targetWindow"
        let holdToDrag = loc "MouseGestures.holdToDrag"
        /// By the pointer once a right press held still is given back to the app: dragging is then
        /// the app's right-drag, and letting go its menu.
        let passedToApp = loc "MouseGestures.passedToApp"
        let browserPreset = loc "MouseGestures.browserPreset"
        let explorerPreset = loc "MouseGestures.explorerPreset"
        let presetFilled (preset:LocalizedText) =
            { en=sprintf "Applied the %s." preset.en; zh=sprintf "已应用%s。" preset.zh; zhHant=sprintf "已套用%s。" preset.zhHant;
              es=sprintf "Se aplicó el %s." preset.es;
              fr=sprintf "Le %s a été appliqué." preset.fr;
              de=sprintf "Die %s wurde übernommen." preset.de;
              pt=sprintf "A %s foi aplicada." preset.pt;
              it=sprintf "Applicata la %s." preset.it;
              ru=sprintf "Применён %s." preset.ru;
              hi=sprintf "%s लागू किया गया।" preset.hi;
              id=sprintf "%s telah diterapkan." preset.id;
              vi=sprintf "Đã áp dụng %s." preset.vi;
              tr=sprintf "%s uygulandı." preset.tr;
              pl=sprintf "Zastosowano %s." preset.pl;
              nl=sprintf "De %s is toegepast." preset.nl;
              th=sprintf "ใช้%sแล้ว" preset.th;
              uk=sprintf "Застосовано %s." preset.uk;
              ja=sprintf "%sを適用しました。" preset.ja; ar=sprintf "طُبّق %s." preset.ar; ko=sprintf "%s 적용 완료" preset.ko } |> inlineLoc
        let startEmpty = loc "MouseGestures.startEmpty"
        let noGesturesAdded = loc "MouseGestures.noGesturesAdded"
        let appGesturesOff = loc "MouseGestures.appGesturesOff"
        let noOwnGestures = loc "MouseGestures.noOwnGestures"
        let offIn (app:string) =
            { en=sprintf "All gestures are off in %s. Use the switch next to the app to turn them back on." app
              zh=sprintf "%s 中的所有手势均已停用。打开应用名称旁的开关即可重新启用。" app
              zhHant=sprintf "%s 中的所有手勢都已停用。開啟應用程式名稱旁的開關即可重新啟用。" app;
              es=sprintf "Todos los gestos están desactivados en %s. Para volver a activarlos, usa el interruptor junto al nombre de la aplicación." app;
              fr=sprintf "Tous les gestes sont désactivés dans %s. Pour les réactiver, utilisez le bouton à côté du nom de l’application." app;
              de=sprintf "In %s sind alle Gesten deaktiviert. Mit dem Schalter neben dem App-Namen können Sie sie wieder aktivieren." app;
              pt=sprintf "Todos os gestos estão desativados em %s. Use o botão ao lado do nome do aplicativo para reativá-los." app;
              it=sprintf "Tutti i gesti sono disattivati in %s. Per riattivarli, usa l’interruttore accanto al nome dell’app." app;
              ru=sprintf "В приложении %s отключены все жесты. Чтобы снова включить их, используйте переключатель рядом с названием приложения." app;
              hi=sprintf "%s में सभी जेस्चर बंद हैं। इन्हें फिर से चालू करने के लिए ऐप के नाम के पास वाला स्विच चालू करें।" app;
              id=sprintf "Semua gestur di %s dinonaktifkan. Gunakan sakelar di samping nama aplikasi untuk mengaktifkannya kembali." app;
              vi=sprintf "Đã tắt tất cả cử chỉ trong %s. Để bật lại, hãy dùng công tắc bên cạnh tên ứng dụng." app;
              tr=sprintf "%s için tüm hareketler kapalı. Yeniden açmak için uygulama adının yanındaki anahtarı kullanın." app;
              pl=sprintf "W aplikacji %s wszystkie gesty są wyłączone. Aby je ponownie włączyć, użyj przełącznika obok nazwy aplikacji." app;
              nl=sprintf "Alle gebaren zijn uitgeschakeld in %s. Zet ze weer aan met de schakelaar naast de naam van de app." app;
              th=sprintf "ปิดท่าทางทั้งหมดใน %s แล้ว หากต้องการเปิดอีกครั้ง ให้เปิดสวิตช์ข้างชื่อแอป" app;
              uk=sprintf "У програмі %s вимкнено всі жести. Щоб знову ввімкнути їх, скористайтеся перемикачем біля назви програми." app;
              ja=sprintf "%s ではすべてのジェスチャーが無効です。再度有効にするには、アプリ名の横のスイッチをオンにしてください。" app
              ar=sprintf "جميع الإيماءات معطّلة في %s. لإعادة تفعيلها، استخدم المفتاح بجانب اسم التطبيق." app
              ko=sprintf "%s에서 모든 제스처가 꺼져 있습니다. 다시 사용하려면 앱 이름 옆의 스위치를 켜세요." app } |> inlineLoc
        let everywhereOff = loc "MouseGestures.everywhereOff"
        let useEverywhere = loc "MouseGestures.useEverywhere"
        /// A gesture's strokes in words, as a screen reader says it and the dialog names it.
        let drawn (gesture:string) =
            let strokes up down left right separator =
                let word index =
                    match gesture.[index] with 'U' -> up | 'D' -> down | 'L' -> left | _ -> right
                let first:string = word 0
                let name = string (System.Char.ToUpperInvariant first.[0])+first.Substring(1)
                if gesture.Length=1 then name else name+separator+word 1
            { en=strokes "up" "down" "left" "right" ", then "
              zh=strokes "向上" "向下" "向左" "向右" "再"
              zhHant=strokes "向上" "向下" "向左" "向右" "再"
              ja=strokes "上" "下" "左" "右" "、次に"
              ar=strokes "لأعلى" "لأسفل" "لليسار" "لليمين" "، ثم "
              ko=strokes "위" "아래" "왼쪽" "오른쪽" ", 이어서 "
              es=strokes "arriba" "abajo" "izquierda" "derecha" ", luego "
              fr=strokes "haut" "bas" "gauche" "droite" ", puis "
              de=strokes "oben" "unten" "links" "rechts" ", dann "
              pt=strokes "cima" "baixo" "esquerda" "direita" ", depois "
              it=strokes "su" "giù" "sinistra" "destra" ", poi "
              ru=strokes "вверх" "вниз" "влево" "вправо" ", затем "
              hi=strokes "ऊपर" "नीचे" "बाएँ" "दाएँ" ", फिर "
              id=strokes "atas" "bawah" "kiri" "kanan" ", lalu "
              vi=strokes "lên" "xuống" "trái" "phải" ", rồi "
              tr=strokes "yukarı" "aşağı" "sol" "sağ" ", sonra "
              pl=strokes "w górę" "w dół" "w lewo" "w prawo" ", następnie "
              nl=strokes "omhoog" "omlaag" "links" "rechts" ", dan "
              th=strokes "ขึ้น" "ลง" "ซ้าย" "ขวา" " แล้ว"
              uk=strokes "вгору" "вниз" "ліворуч" "праворуч" ", потім " } |> inlineLoc
        /// What a key sent by a preset is called, where it has no name of the user's.
        let back = loc "MouseGestures.back"
        let forward = loc "MouseGestures.forward"
        let closeWebTab = loc "MouseGestures.closeWebTab"
        let upOneFolder = loc "MouseGestures.upOneFolder"
        // The add-gesture dialog.
        let appliesTo (scope:string) = { en=sprintf "Scope · %s" scope; zh=sprintf "适用范围 · %s" scope; zhHant=sprintf "適用範圍 · %s" scope;
                                         es=sprintf "Ámbito · %s" scope;
                                         fr=sprintf "Portée · %s" scope;
                                         de=sprintf "Geltungsbereich · %s" scope;
                                         pt=sprintf "Escopo · %s" scope;
                                         it=sprintf "Ambito · %s" scope;
                                         ru=sprintf "Область действия · %s" scope;
                                         hi=sprintf "दायरा · %s" scope;
                                         id=sprintf "Cakupan · %s" scope;
                                         vi=sprintf "Phạm vi · %s" scope;
                                         tr=sprintf "Kapsam · %s" scope;
                                         pl=sprintf "Zakres · %s" scope;
                                         nl=sprintf "Bereik · %s" scope;
                                         th=sprintf "ขอบเขต · %s" scope;
                                         uk=sprintf "Область дії · %s" scope;
                                         ja=sprintf "適用範囲 · %s" scope; ar=sprintf "نطاق التطبيق · %s" scope; ko=sprintf "적용 범위 · %s" scope } |> inlineLoc
        let pickOne = loc "MouseGestures.pickOne"
        let thisApp = loc "MouseGestures.thisApp"
        let findCommand = loc "MouseGestures.findCommand"
        let usedEverywhere = loc "MouseGestures.usedEverywhere"
        let used = loc "MouseGestures.used"
        let replaceAction = loc "MouseGestures.replaceAction"
        let confirmReplacement oldAction newAction =
            { en=sprintf "Replace “%s” with “%s” at this position?" oldAction newAction;
              zh=sprintf "要将这个位置的“%s”替换为“%s”吗？" oldAction newAction; zhHant=sprintf "要將這個位置的「%s」替換為「%s」嗎？" oldAction newAction;
              es=sprintf "¿Sustituir «%s» por «%s» en esta posición?" oldAction newAction;
              fr=sprintf "Remplacer « %s » par « %s » à cet emplacement ?" oldAction newAction;
              de=sprintf "„%s“ an dieser Position durch „%s“ ersetzen?" oldAction newAction;
              pt=sprintf "Substituir “%s” por “%s” nesta posição?" oldAction newAction;
              it=sprintf "Sostituire «%s» con «%s» in questa posizione?" oldAction newAction;
              ru=sprintf "Заменить «%s» на «%s» в этой позиции?" oldAction newAction;
              hi=sprintf "इस स्थान पर “%s” की जगह “%s” रखें?" oldAction newAction;
              id=sprintf "Ganti “%s” dengan “%s” di posisi ini?" oldAction newAction;
              vi=sprintf "Thay “%s” bằng “%s” tại vị trí này?" oldAction newAction;
              tr=sprintf "Bu konumda “%s” yerine “%s” kullanılsın mı?" oldAction newAction;
              pl=sprintf "Czy zastąpić „%s” akcją „%s” w tym miejscu?" oldAction newAction;
              nl=sprintf "‘%s’ op deze positie vervangen door ‘%s’?" oldAction newAction;
              th=sprintf "แทนที่ “%s” ด้วย “%s” ที่ตำแหน่งนี้หรือไม่" oldAction newAction;
              uk=sprintf "Замінити «%s» на «%s» у цій позиції?" oldAction newAction;
              ja=sprintf "この位置の「%s」を「%s」に置き換えますか？" oldAction newAction; ko=sprintf "이 위치의 ‘%s’을(를) ‘%s’(으)로 바꾸시겠어요?" oldAction newAction;
              ar=sprintf "هل تريد تغيير «%s» إلى «%s» في هذا الموضع؟" oldAction newAction } |> inlineLoc
        let replaces (action:string) =
            { en=sprintf "Replaces “%s”" action; zh=sprintf "将替换“%s”" action
              zhHant=sprintf "將替換「%s」" action;
              es=sprintf "reemplaza a «%s»" action;
              fr=sprintf "Remplace « %s »" action;
              de=sprintf "ersetzt „%s“" action;
              pt=sprintf "substitui “%s”" action;
              it=sprintf "sostituisce «%s»" action;
              ru=sprintf "заменяет «%s»" action;
              hi=sprintf "“%s” की जगह लेगा" action;
              id=sprintf "menggantikan “%s”" action;
              vi=sprintf "thay thế “%s”" action;
              tr=sprintf "“%s” yerine geçer" action;
              pl=sprintf "zastępuje „%s”" action;
              nl=sprintf "vervangt ‘%s’" action;
              th=sprintf "แทนที่ “%s”" action;
              uk=sprintf "замінює «%s»" action;
              ja=sprintf "「%s」を置き換えます" action; ar=sprintf "تستبدل «%s»" action; ko=sprintf "‘%s’ 대신 실행" action } |> inlineLoc
        let runCommand = loc "MouseGestures.runCommand"
        let sendKeys = loc "MouseGestures.sendKeys"
        let runProgram = loc "MouseGestures.runProgram"
        let chooseCommand = loc "MouseGestures.chooseCommand"
        let programTarget = loc "MouseGestures.programTarget"
        let programArgs = loc "MouseGestures.programArgs"
        let runHidden = loc "MouseGestures.runHidden"
        let runHiddenHelp = loc "MouseGestures.runHiddenHelp"
        let chooseApp = loc "MouseGestures.chooseApp"
        let browseFile = loc "MouseGestures.browseFile"
        let noInstalledApps = loc "MouseGestures.noInstalledApps"
        let chooseProgram = loc "MouseGestures.chooseProgram"
        let executableFiles = loc "MouseGestures.executableFiles"
        let name = loc "MouseGestures.name"
        let programDisplayName = loc "MouseGestures.programDisplayName"
        let add = loc "MouseGestures.add"
        let needGesture = loc "MouseGestures.needGesture"
        let needCommand = loc "MouseGestures.needCommand"
        let needKeys = loc "MouseGestures.needKeys"
        let needTarget = loc "MouseGestures.needTarget"
        // Edge scroll & screen corners.
        let edgeTop = loc "MouseGestures.edgeTop"
        let edgeBottom = loc "MouseGestures.edgeBottom"
        let edgeLeft = loc "MouseGestures.edgeLeft"
        let edgeRight = loc "MouseGestures.edgeRight"
        let scrollUp = loc "MouseGestures.scrollUp"
        let scrollDown = loc "MouseGestures.scrollDown"
        let cornerTopLeft = loc "MouseGestures.cornerTopLeft"
        let cornerTopRight = loc "MouseGestures.cornerTopRight"
        let cornerBottomLeft = loc "MouseGestures.cornerBottomLeft"
        let cornerBottomRight = loc "MouseGestures.cornerBottomRight"
        let chooseAction = loc "MouseGestures.chooseAction"
        let noAction = loc "MouseGestures.noAction"
        let deleteBinding = loc "MouseGestures.deleteBinding"
        let removeAction = loc "MouseGestures.removeAction"
        let customCommandsHeading = loc "MouseGestures.customCommandsHeading"
        let customCommandsNote = loc "MouseGestures.customCommandsNote"
        let addCustomCommand = loc "MouseGestures.addCustomCommand"
        let editCustomCommand = loc "MouseGestures.editCustomCommand"
        let customCommandsEmpty = loc "MouseGestures.customCommandsEmpty"

    module AppRules =
        let differentPermissions =
            loc "AppRules.differentPermissions"
        let permissionGuide =
            loc "AppRules.permissionGuide"
        let permissionHint =
            loc "AppRules.permissionHint"
        let deleteRule = loc "AppRules.deleteRule"
        /// Several apps sharing one named group, as opposed to each app's windows grouping by themselves.
        let groupingRules = loc "AppRules.groupingRules"
        let applications = loc "AppRules.applications"
        let addGroup = loc "AppRules.addGroup"
        /// Shown while Groups across apps is empty.
        let noGroups = loc "AppRules.noGroups"
        /// The name a new group starts with.
        let newGroup number = { en=sprintf "Group %d" number; zh=sprintf "分组 %d" number; zhHant=sprintf "群組 %d" number;
                                es=sprintf "Grupo %d" number;
                                fr=sprintf "Groupe %d" number;
                                de=sprintf "Gruppe %d" number;
                                pt=sprintf "Grupo %d" number;
                                it=sprintf "Gruppo %d" number;
                                ru=sprintf "Группа %d" number;
                                hi=sprintf "समूह %d" number;
                                id=sprintf "Grup %d" number;
                                vi=sprintf "Nhóm %d" number;
                                tr=sprintf "Grup %d" number;
                                pl=sprintf "Grupa %d" number;
                                nl=sprintf "Groep %d" number;
                                th=sprintf "กลุ่ม %d" number;
                                uk=sprintf "Група %d" number;
                                ja=sprintf "グループ %d" number; ar=sprintf "المجموعة %d" number; ko=sprintf "그룹 %d" number } |> inlineLoc
        let groupRulesHelp = loc "AppRules.groupRulesHelp"
        /// Manual groups include both dragged tabs and groups created with the picker.
        let handMadeHeading count = { en=sprintf "Groups created manually (%d)" count; zh=sprintf "手动分组（%d）" count; zhHant=sprintf "手動建立的群組（%d）" count;
                                      es=sprintf "Grupos creados manualmente (%d)" count;
                                      fr=sprintf "Groupes créés manuellement (%d)" count;
                                      de=sprintf "Manuell erstellte Gruppen (%d)" count;
                                      pt=sprintf "Grupos criados manualmente (%d)" count;
                                      it=sprintf "Gruppi creati manualmente (%d)" count;
                                      ru=sprintf "Группы, созданные вручную (%d)" count;
                                      hi=sprintf "मैन्युअल रूप से बनाए गए समूह (%d)" count;
                                      id=sprintf "Grup yang dibuat secara manual (%d)" count;
                                      vi=sprintf "Nhóm được tạo thủ công (%d)" count;
                                      tr=sprintf "Elle oluşturulan gruplar (%d)" count;
                                      pl=sprintf "Grupy utworzone ręcznie (%d)" count;
                                      nl=sprintf "Handmatig gemaakte groepen (%d)" count;
                                      th=sprintf "กลุ่มที่สร้างด้วยตนเอง (%d)" count;
                                      uk=sprintf "Групи, створені вручну (%d)" count;
                                      ja=sprintf "手動グループ（%d）" count; ar=sprintf "مجموعات يدوية (%d)" count; ko=sprintf "수동 그룹(%d)" count } |> inlineLoc
        let handMadeHelp = loc "AppRules.handMadeHelp"
        let application = loc "AppRules.application"
        let chooseApplication = loc "AppRules.chooseApplication"
        /// Hover tips on a group's buttons.
        let ungroup = loc "AppRules.ungroup"
        let removeFromGroup = loc "AppRules.removeFromGroup"
        let multiPickHint = loc "AppRules.multiPickHint"
        let browseApplication = loc "AppRules.browseApplication"
        let findApplication = loc "AppRules.findApplication"
        let applicationFiles = loc "AppRules.applicationFiles"
        let allWindows = loc "AppRules.allWindows"
        let targetGroup = loc "AppRules.targetGroup"
        let enabled = loc "AppRules.enabled"
        let requiredFields = loc "AppRules.requiredFields"
        let requiredTitle = loc "AppRules.requiredTitle"
        let invalidPattern details = { en="The pattern cannot be used: " + details; zh="无法使用这个模式：" + details; zhHant="無法使用這個模式：" + details;
                                       es="No se puede usar el patrón: " + details;
                                       fr="Le motif ne peut pas être utilisé : " + details;
                                       de="Das Muster kann nicht verwendet werden: " + details;
                                       pt="O padrão não pode ser usado: " + details;
                                       it="Impossibile usare il pattern: " + details;
                                       ru="Невозможно использовать шаблон: " + details;
                                       hi="पैटर्न का उपयोग नहीं किया जा सकता है: " + details;
                                       id="Pola tidak dapat digunakan: " + details;
                                       vi="Không thể sử dụng mẫu: " + details;
                                       tr="Desen kullanılamıyor: " + details;
                                       pl="Nie można użyć wzorca: " + details;
                                       nl="Het patroon kan niet worden gebruikt: " + details;
                                       th="ไม่สามารถใช้รูปแบบนี้ได้: " + details;
                                       uk="Неможливо використати шаблон: " + details;
                                       ja="このパターンは使えません: " + details; ar="تعذر استخدام هذا النمط: " + details; ko="이 패턴은 사용할 수 없습니다: " + details } |> inlineLoc
        /// What a rule can look at beside the app, as the condition's first choice.
        let windowTitle = loc "AppRules.windowTitle"
        let windowClass = loc "AppRules.windowClass"
        let commandLine = loc "AppRules.commandLine"
        /// What each field is and when to match on it, under the condition dialog's heading.
        let tabTitle = loc "AppRules.tabTitle"
        let tabTitleHint = loc "AppRules.tabTitleHint"
        let windowTitleHint = loc "AppRules.windowTitleHint"
        let windowClassHint = loc "AppRules.windowClassHint"
        let commandLineHint = loc "AppRules.commandLineHint"
        /// Over the chip's menu: what its choices decide.
        let menuHeading = loc "AppRules.menuHeading"
        /// Over an empty list of command lines: the app's windows are open, with nothing after the program.
        let noArguments = loc "AppRules.noArguments"
        let openWindowsNow = loc "AppRules.openWindowsNow"
        let noOpenWindows = loc "AppRules.noOpenWindows"
        /// The chip's menu: a field to match on, which asks for the condition in a dialog.
        let conditionChoice field = { en=field+"…"; zh=field+"…"; zhHant=field+"…";
                                      es=field+"…";
                                      fr=field+"…";
                                      de=field+"…";
                                      pt=field+"…";
                                      it=field+"…";
                                      ru=field+"…";
                                      hi=field+"…";
                                      id=field+"…";
                                      vi=field+"…";
                                      tr=field+"…";
                                      pl=field+"…";
                                      nl=field+"…";
                                      th=field+"…";
                                      uk=field+"…";
                                      ja=field+"…"; ar=field+"…"; ko=field+"…" } |> inlineLoc
        /// The condition dialog's title: the app whose chip opened it and the field it matches on.
        let conditionFor app field = { en=sprintf "%s – %s" app field; zh=sprintf "%s · %s" app field; zhHant=sprintf "%s · %s" app field;
                                       es=sprintf "%s – %s" app field;
                                       fr=sprintf "%s – %s" app field;
                                       de=sprintf "%s – %s" app field;
                                       pt=sprintf "%s – %s" app field;
                                       it=sprintf "%s – %s" app field;
                                       ru=sprintf "%s – %s" app field;
                                       hi=sprintf "%s – %s" app field;
                                       id=sprintf "%s – %s" app field;
                                       vi=sprintf "%s – %s" app field;
                                       tr=sprintf "%s – %s" app field;
                                       pl=sprintf "%s – %s" app field;
                                       nl=sprintf "%s – %s" app field;
                                       th=sprintf "%s – %s" app field;
                                       uk=sprintf "%s – %s" app field;
                                       ja=sprintf "%s – %s" app field; ar=sprintf "%s – %s" app field; ko=sprintf "%s – %s" app field } |> inlineLoc
        /// Said on hover over a chip that takes only some of its app's windows.
        let conditionNote field (method:string) pattern =
            { en=sprintf "%s · %s · “%s”" field method pattern; zh=sprintf "%s · %s · “%s”" field method pattern
              zhHant=sprintf "%s · %s · 「%s」" field method pattern;
              es=sprintf "%s · %s · «%s»" field method pattern;
              fr=sprintf "%s · %s · « %s »" field method pattern;
              de=sprintf "%s · %s · „%s“" field method pattern;
              pt=sprintf "%s · %s · “%s”" field method pattern;
              it=sprintf "%s · %s · «%s»" field method pattern;
              ru=sprintf "%s · %s · «%s»" field method pattern;
              hi=sprintf "%s · %s · “%s”" field method pattern;
              id=sprintf "%s · %s · “%s”" field method pattern;
              vi=sprintf "%s · %s · “%s”" field method pattern;
              tr=sprintf "%s · %s · “%s”" field method pattern;
              pl=sprintf "%s · %s · „%s”" field method pattern;
              nl=sprintf "%s · %s · ‘%s’" field method pattern;
              th=sprintf "%s · %s · “%s”" field method pattern;
              uk=sprintf "%s · %s · «%s»" field method pattern;
              ja=sprintf "%s · %s · 「%s」" field method pattern; ar=sprintf "%s · %s · «%s»" field method pattern; ko=sprintf "%s · %s · ‘%s’" field method pattern } |> inlineLoc
        let description = loc "AppRules.description"
        let tabs = loc "AppRules.tabs"
        /// Each app's windows join one group of their own; named as in the tab menu.
        let autoGroup = loc "AppRules.autoGroup"
        /// ApplicationFrameHost.exe, which hosts every Store (UWP) app: Settings, Calculator, Photos.
        let windowsApps = loc "AppRules.windowsApps"
        /// Explain why an open window cannot rejoin its manual group after a restart.
        let temporaryGroup = loc "AppRules.temporaryGroup"
        let unidentifiedWindow = loc "AppRules.unidentifiedWindow"
        let notKept = loc "AppRules.notKept"
        let saveRule = loc "AppRules.saveRule"
        let moveRules = loc "AppRules.moveRules"
        let previousTitle = loc "AppRules.previousTitle"
        /// Shown over the icon of a group made by dragging tabs together.
        let handMadeGroups = loc "AppRules.handMadeGroups"
        let scanning = loc "AppRules.scanning"
        let scanFailed details = { en="Scan failed: " + details; zh="扫描失败：" + details; zhHant="掃描失敗：" + details;
                                   es="Error al escanear: " + details;
                                   fr="Échec de l’analyse : " + details;
                                   de="Scannen fehlgeschlagen: " + details;
                                   pt="Falha ao escanear: " + details;
                                   it="Scansione non riuscita: " + details;
                                   ru="Ошибка сканирования: " + details;
                                   hi="स्कैन विफल रहा: " + details;
                                   id="Pemindaian gagal: " + details;
                                   vi="Quét không thành công: " + details;
                                   tr="Tarama başarısız oldu: " + details;
                                   pl="Skanowanie nie powiodło się: " + details;
                                   nl="Scannen mislukt: " + details;
                                   th="การสแกนล้มเหลว: " + details;
                                   uk="Сканування не вдалося: " + details;
                                   ja="スキャンに失敗しました: " + details; ar="فشل الفحص: " + details; ko="스캔 실패: " + details } |> inlineLoc

    module Workspaces =
        let workspace = loc "Workspaces.workspace"
        let group = loc "Workspaces.group"
        let expectedNumber = loc "Workspaces.expectedNumber"
        let expectedText = loc "Workspaces.expectedText"
        let invalidDimensions = loc "Workspaces.invalidDimensions"
        let attachmentFailed = loc "Workspaces.attachmentFailed"
        let independentWindows = loc "Workspaces.independentWindows"
        let launchMissing = loc "Workspaces.launchMissing"
        let launchMissingDescription = loc "Workspaces.launchMissingDescription"
        let includeIndependent = loc "Workspaces.includeIndependent"
        let independentDescription = loc "Workspaces.independentDescription"
        /// The page's two parts: the groups as they are, to rearrange, over the saved workspaces.
        let groupsNow = loc "Workspaces.groupsNow"
        let groupsNowDescription = loc "Workspaces.groupsNowDescription"
        let savedWorkspaces = loc "Workspaces.savedWorkspaces"
        let savedDescription = loc "Workspaces.savedDescription"
        let help = loc "Workspaces.help"
        /// Saving makes a new workspace of the windows as they are; restoring acts on the selected one.
        let saveCurrent = loc "Workspaces.saveCurrent"
        let restoreSelected = loc "Workspaces.restoreSelected"
        let editTitle name = { en=sprintf "Edit %s" name; zh=sprintf "编辑 %s" name; zhHant=sprintf "編輯「%s」" name;
                               es=sprintf "Editar %s" name;
                               fr=sprintf "Modifier %s" name;
                               de=sprintf "%s bearbeiten" name;
                               pt=sprintf "Editar %s" name;
                               it=sprintf "Modifica %s" name;
                               ru=sprintf "Изменить «%s»" name;
                               hi=sprintf "%s संपादित करें" name;
                               id=sprintf "Edit %s" name;
                               vi=sprintf "Chỉnh sửa %s" name;
                               tr=sprintf "%s öğesini düzenle" name;
                               pl=sprintf "Edytuj %s" name;
                               nl=sprintf "%s bewerken" name;
                               th=sprintf "แก้ไข %s" name;
                               uk=sprintf "Редагувати «%s»" name;
                               ja=sprintf "%s を編集" name; ar=sprintf "تحرير %s" name; ko=sprintf "%s 편집" name } |> inlineLoc
        let matchMethod = loc "Workspaces.matchMethod"
        let exactMatch = loc "Workspaces.exactMatch"
        let startsWith = loc "Workspaces.startsWith"
        let endsWith = loc "Workspaces.endsWith"
        let contains = loc "Workspaces.contains"
        let regularExpression = loc "Workspaces.regularExpression"
        let restoreTitle = loc "Workspaces.restoreTitle"
        /// The result counts windows in three states, each with its mark.
        let restoredState = loc "Workspaces.restoredState"
        let notFoundState = loc "Workspaces.notFoundState"
        let failedState = loc "Workspaces.failedState"
        /// Windows are matched by app when their title changed, so one not found is closed.
        let notFoundHint = loc "Workspaces.notFoundHint"
        let launchApps count =
            { en=(if count=1 then "Launch the app and retry" else sprintf "Launch %d apps and retry" count)
              zh=sprintf "启动 %d 个应用并重试" count
              zhHant=sprintf "啟動 %d 個應用程式並重試" count;
              es=(if count=1 then "Iniciar la aplicación y reintentar" else sprintf "Iniciar %d aplicaciones y reintentar" count);
              fr=(if count=1 then "Lancer l’application et réessayer" else sprintf "Lancer %d applications et réessayer" count);
              de=(if count=1 then "App starten und erneut versuchen" else sprintf "%d Apps starten und erneut versuchen" count);
              pt=(if count=1 then "Iniciar o aplicativo e tentar novamente" else sprintf "Iniciar %d aplicativos e tentar novamente" count);
              it=(if count=1 then "Avvia l’app e riprova" else sprintf "Avvia %d app e riprova" count);
              ru=(if count=1 then "Запустить приложение и повторить попытку" else sprintf "Запустить приложения (%d) и повторить попытку" count);
              hi=(if count=1 then "ऐप शुरू करें और फिर कोशिश करें" else sprintf "%d ऐप शुरू करें और फिर कोशिश करें" count);
              id=(if count=1 then "Jalankan aplikasi dan coba lagi" else sprintf "Jalankan %d aplikasi dan coba lagi" count);
              vi=(if count=1 then "Mở ứng dụng và thử lại" else sprintf "Mở %d ứng dụng và thử lại" count);
              tr=(if count=1 then "Uygulamayı başlat ve yeniden dene" else sprintf "%d uygulamayı başlat ve yeniden dene" count);
              pl=(if count=1 then "Uruchom aplikację i spróbuj ponownie" else sprintf "Uruchom aplikacje (%d) i spróbuj ponownie" count);
              nl=(if count=1 then "App starten en opnieuw proberen" else sprintf "%d apps starten en opnieuw proberen" count);
              th=(if count=1 then "เปิดแอปแล้วลองอีกครั้ง" else sprintf "เปิดแอป %d แอปแล้วลองอีกครั้ง" count);
              uk=(if count=1 then "Запустити програму й повторити спробу" else sprintf "Запустити програми (%d) й повторити спробу" count);
              ja=sprintf "%d 個のアプリを起動して再試行" count
              ar=(if count=1 then "تشغيل التطبيق وإعادة المحاولة" else sprintf "تشغيل التطبيقات (%d) وإعادة المحاولة" count)
              ko=(if count=1 then "앱을 실행하고 다시 시도" else sprintf "앱 %d개를 실행하고 다시 시도" count) } |> inlineLoc
        let launchingApps count =
            { en=(if count=1 then "Launching the app…" else sprintf "Launching %d apps…" count)
              zh=sprintf "正在启动 %d 个应用…" count
              zhHant=sprintf "正在啟動 %d 個應用程式…" count;
              es=(if count=1 then "Iniciando la aplicación…" else sprintf "Iniciando %d aplicaciones…" count);
              fr=(if count=1 then "Lancement de l’application…" else sprintf "Lancement de %d applications…" count);
              de=(if count=1 then "App wird gestartet…" else sprintf "%d Apps werden gestartet…" count);
              pt=(if count=1 then "Iniciando o aplicativo…" else sprintf "Iniciando %d aplicativos…" count);
              it=(if count=1 then "Avvio dell’app…" else sprintf "Avvio di %d app…" count);
              ru=(if count=1 then "Запуск приложения…" else sprintf "Запуск приложений (%d)…" count);
              hi=(if count=1 then "ऐप शुरू हो रहा है…" else sprintf "%d ऐप शुरू हो रहे हैं…" count);
              id=(if count=1 then "Menjalankan aplikasi…" else sprintf "Menjalankan %d aplikasi…" count);
              vi=(if count=1 then "Đang mở ứng dụng…" else sprintf "Đang mở %d ứng dụng…" count);
              tr=(if count=1 then "Uygulama başlatılıyor…" else sprintf "%d uygulama başlatılıyor…" count);
              pl=(if count=1 then "Uruchamianie aplikacji…" else sprintf "Uruchamianie aplikacji (%d)…" count);
              nl=(if count=1 then "App wordt gestart…" else sprintf "%d apps worden gestart…" count);
              th=(if count=1 then "กำลังเปิดแอป…" else sprintf "กำลังเปิดแอป %d แอป…" count);
              uk=(if count=1 then "Запуск програми…" else sprintf "Запуск програм (%d)…" count);
              ja=sprintf "%d 個のアプリを起動中…" count
              ar=(if count=1 then "جارٍ تشغيل التطبيق…" else sprintf "جارٍ تشغيل التطبيقات (%d)…" count)
              ko=(if count=1 then "앱 실행 중…" else sprintf "앱 %d개 실행 중…" count) } |> inlineLoc
        let noneSaved = loc "Workspaces.noneSaved"
        let invalidSetting = loc "Workspaces.invalidSetting"
        let dataWarnings = loc "Workspaces.dataWarnings"
        let titleInvalid = loc "Workspaces.titleInvalid"
        let unknownMatchMethod = loc "Workspaces.unknownMatchMethod"
        let expectedObject = loc "Workspaces.expectedObject"
        let expectedList = loc "Workspaces.expectedList"
        let missingPlacement = loc "Workspaces.missingPlacement"
        let invalidTabLayout = loc "Workspaces.invalidTabLayout"
        let invalidSplit = loc "Workspaces.invalidSplit"
        let noValidWindows = loc "Workspaces.noValidWindows"
        let unsupportedVersion = loc "Workspaces.unsupportedVersion"

    module Diagnostics =
        let rawReport = loc "Diagnostics.rawReport"
        let taskbarSummary = loc "Diagnostics.taskbarSummary"
        let combinedCount a b = { en=sprintf "Groups with combined icons · %d/%d" a b; zh=sprintf "图标已合并的分组 · %d/%d" a b; zhHant=sprintf "已合併圖示的群組 · %d/%d" a b;
                                  es=sprintf "Grupos con iconos combinados · %d/%d" a b;
                                  fr=sprintf "Groupes dont les icônes sont combinées · %d/%d" a b;
                                  de=sprintf "Gruppen mit kombinierten Symbolen · %d/%d" a b;
                                  pt=sprintf "Grupos com ícones combinados · %d/%d" a b;
                                  it=sprintf "Gruppi con icone combinate · %d/%d" a b;
                                  ru=sprintf "Группы с объединёнными значками · %d/%d" a b;
                                  hi=sprintf "जिन समूहों के आइकन एक साथ दिखते हैं · %d/%d" a b;
                                  id=sprintf "Grup dengan ikon gabungan · %d/%d" a b;
                                  vi=sprintf "Nhóm đã gộp biểu tượng · %d/%d" a b;
                                  tr=sprintf "Simgeleri birleştirilen gruplar · %d/%d" a b;
                                  pl=sprintf "Grupy z połączonymi ikonami · %d/%d" a b;
                                  nl=sprintf "Groepen met gecombineerde pictogrammen · %d/%d" a b;
                                  th=sprintf "กลุ่มที่รวมไอคอนแล้ว · %d/%d" a b;
                                  uk=sprintf "Групи з об’єднаними піктограмами · %d/%d" a b;
                                  ja=sprintf "アイコンを結合したグループ · %d/%d" a b; ar=sprintf "المجموعات ذات الأيقونات المدمجة · %d/%d" a b; ko=sprintf "아이콘을 합친 그룹 · %d/%d" a b } |> inlineLoc
        let noGroups = loc "Diagnostics.noGroups"
        let groupLine i n = { en=sprintf "Group %d (%d windows)" i n; zh=sprintf "分组 %d（%d 个窗口）" i n; zhHant=sprintf "群組 %d（%d 個視窗）" i n;
                              es=sprintf "Grupo %d (ventanas: %d)" i n;
                              fr=sprintf "Groupe %d (fenêtres : %d)" i n;
                              de=sprintf "Gruppe %d (%d Fenster)" i n;
                              pt=sprintf "Grupo %d (janelas: %d)" i n;
                              it=sprintf "Gruppo %d (finestre: %d)" i n;
                              ru=sprintf "Группа %d (окон: %d)" i n;
                              hi=sprintf "समूह %d (%d विंडो)" i n;
                              id=sprintf "Grup %d (%d jendela)" i n;
                              vi=sprintf "Nhóm %d (%d cửa sổ)" i n;
                              tr=sprintf "Grup %d (%d pencere)" i n;
                              pl=sprintf "Grupa %d (liczba okien: %d)" i n;
                              nl=sprintf "Groep %d (aantal vensters: %d)" i n;
                              th=sprintf "กลุ่ม %d (%d หน้าต่าง)" i n;
                              uk=sprintf "Група %d (вікон: %d)" i n;
                              ja=sprintf "グループ %d（ウィンドウ %d 個）" i n; ar=sprintf "المجموعة %d (عدد النوافذ: %d)" i n; ko=sprintf "그룹 %d (창 %d개)" i n } |> inlineLoc
        let combined = loc "Diagnostics.combined"
        let singleWindow = loc "Diagnostics.singleWindow"
        let displays = loc "Diagnostics.displays"
        let display i = { en=sprintf "Display %d" i; zh=sprintf "显示器 %d" i; zhHant=sprintf "顯示器 %d" i;
                          es=sprintf "Pantalla %d" i;
                          fr=sprintf "Écran %d" i;
                          de=sprintf "Bildschirm %d" i;
                          pt=sprintf "Tela %d" i;
                          it=sprintf "Schermo %d" i;
                          ru=sprintf "Монитор %d" i;
                          hi=sprintf "डिस्प्ले %d" i;
                          id=sprintf "Layar %d" i;
                          vi=sprintf "Màn hình %d" i;
                          tr=sprintf "Ekran %d" i;
                          pl=sprintf "Monitor %d" i;
                          nl=sprintf "Beeldscherm %d" i;
                          th=sprintf "จอแสดงผล %d" i;
                          uk=sprintf "Монітор %d" i;
                          ja=sprintf "ディスプレイ %d" i; ar=sprintf "الشاشة %d" i; ko=sprintf "디스플레이 %d" i } |> inlineLoc
        let primary = loc "Diagnostics.primary"
        let unknown = loc "Diagnostics.unknown"
        let environmentTitle = loc "Diagnostics.environmentTitle"
        let recentCrashes = loc "Diagnostics.recentCrashes"
        let description = loc "Diagnostics.description"
        let copyReport = loc "Diagnostics.copyReport"
        let includeWindowsHelp = loc "Diagnostics.includeWindowsHelp"
        let refreshReport = loc "Diagnostics.refreshReport"
        let reportCopied = loc "Diagnostics.reportCopied"
        let reportRefreshed = loc "Diagnostics.reportRefreshed"
        let reportTitle = loc "Diagnostics.reportTitle"
        let projectPage = loc "Diagnostics.projectPage"
        let reportIssue = loc "Diagnostics.reportIssue"
        let releases = loc "Diagnostics.releases"
        let releasesHint = loc "Diagnostics.releasesHint"
        let openCrashLog = loc "Diagnostics.openCrashLog"
        let resourcesTitle = loc "Diagnostics.resourcesTitle"
        let resourcesHelp = loc "Diagnostics.resourcesHelp"
        let chartsHelp = loc "Diagnostics.chartsHelp"
        /// When the charts start; they always run to now.
        let chartsSince (time:string) = { en=sprintf "Since %s" time; zh=sprintf "自 %s 起" time; zhHant=sprintf "自 %s 起" time;
                                          es=sprintf "Desde %s" time;
                                          fr=sprintf "Depuis %s" time;
                                          de=sprintf "Seit %s" time;
                                          pt=sprintf "Desde %s" time;
                                          it=sprintf "Da %s" time;
                                          ru=sprintf "С %s" time;
                                          hi=sprintf "%s से" time;
                                          id=sprintf "Sejak %s" time;
                                          vi=sprintf "Từ %s" time;
                                          tr=sprintf "Başlangıç: %s" time;
                                          pl=sprintf "Od %s" time;
                                          nl=sprintf "Sinds %s" time;
                                          th=sprintf "ตั้งแต่ %s" time;
                                          uk=sprintf "З %s" time;
                                          ja=sprintf "%s から" time; ar=sprintf "منذ %s" time; ko=sprintf "%s부터" time } |> inlineLoc
        let advanced = loc "Diagnostics.advanced"
        let minutePeak = loc "Diagnostics.minutePeak"
        let average = loc "Diagnostics.average"
        let charts = loc "Diagnostics.charts"
        let chartsMemory = loc "Diagnostics.chartsMemory"
        let chartsSystemObjects = loc "Diagnostics.chartsSystemObjects"
        let chartsWindowEvents = loc "Diagnostics.chartsWindowEvents"
        let chartsGroupsTabs = loc "Diagnostics.chartsGroupsTabs"
        /// What each figure is, shown while it is pointed at.
        let pointForMeaning = loc "Diagnostics.pointForMeaning"
        let privateMemoryMeaning = loc "Diagnostics.privateMemoryMeaning"
        let dotNetObjectsMeaning = loc "Diagnostics.dotNetObjectsMeaning"
        let heapFreeMeaning = loc "Diagnostics.heapFreeMeaning"
        let tabPicturesMeaning = loc "Diagnostics.tabPicturesMeaning"
        let compiledCodeMeaning = loc "Diagnostics.compiledCodeMeaning"
        let libraryDataMeaning = loc "Diagnostics.libraryDataMeaning"
        let threadStacksMeaning = loc "Diagnostics.threadStacksMeaning"
        let otherMemoryMeaning = loc "Diagnostics.otherMemoryMeaning"
        let cpuMeaning = loc "Diagnostics.cpuMeaning"
        let physicalMemoryMeaning = loc "Diagnostics.physicalMemoryMeaning"
        let threadsMeaning = loc "Diagnostics.threadsMeaning"
        let handlesMeaning = loc "Diagnostics.handlesMeaning"
        let gdiObjectsMeaning = loc "Diagnostics.gdiObjectsMeaning"
        let userObjectsMeaning = loc "Diagnostics.userObjectsMeaning"
        let eventHooksMeaning = loc "Diagnostics.eventHooksMeaning"
        let desktopHooksMeaning = loc "Diagnostics.desktopHooksMeaning"
        let groupsMeaning = loc "Diagnostics.groupsMeaning"
        let tabsMeaning = loc "Diagnostics.tabsMeaning"
        let dotNetObjects = loc "Diagnostics.dotNetObjects"
        let heapFree = loc "Diagnostics.heapFree"
        let compiledCode = loc "Diagnostics.compiledCode"
        let libraryData = loc "Diagnostics.libraryData"
        let threadStacks = loc "Diagnostics.threadStacks"
        let otherMemory = loc "Diagnostics.otherMemory"
        let collecting = loc "Diagnostics.collecting"
        let cpu = loc "Diagnostics.cpu"
        let privateMemory = loc "Diagnostics.privateMemory"
        let physicalMemory = loc "Diagnostics.physicalMemory"
        let managedHeap = loc "Diagnostics.managedHeap"
        let tabPictures = loc "Diagnostics.tabPictures"
        let threads = loc "Diagnostics.threads"
        let handles = loc "Diagnostics.handles"
        let gdiObjects = loc "Diagnostics.gdiObjects"
        let userObjects = loc "Diagnostics.userObjects"
        let eventHooks = loc "Diagnostics.eventHooks"
        let desktopHooks = loc "Diagnostics.desktopHooks"
        let groups = loc "Diagnostics.groups"
        let tabs = loc "Diagnostics.tabs"
#endif
