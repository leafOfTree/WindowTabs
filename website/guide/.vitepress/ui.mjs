function labels(
  skipToContentLabel, lightModeSwitchTitle, darkModeSwitchTitle, contents, toggleSection,
  moreOptions, navigation, permalink, copyCode, copied,
  title, quote, linkText
) {
  return {
    skipToContentLabel, lightModeSwitchTitle, darkModeSwitchTitle,
    contents, toggleSection, moreOptions, navigation, permalink, copyCode, copied,
    notFound: { title, quote, linkText, linkLabel: linkText }
  }
}

export const ui = {
  root: labels(
    'Skip to content', 'Switch to light theme', 'Switch to dark theme', 'Guide contents', 'Expand or collapse',
    'More options', 'Navigation menu', 'Link to', 'Copy code', 'Copied',
    'Page not found', 'Check the address or choose a topic from the guide.', 'Open the guide'
  ),
  zh: labels(
    '跳到正文', '切换到浅色主题', '切换到深色主题', '指南目录', '展开或折叠',
    '更多选项', '导航菜单', '跳转到本节', '复制代码', '已复制',
    '找不到此页面', '请检查网址，或从指南中选择其他主题。', '打开使用指南'
  ),
  'zh-Hant': labels(
    '跳至主要內容', '切換為淺色主題', '切換為深色主題', '指南目錄', '展開或收合',
    '更多選項', '導覽選單', '前往本節', '複製程式碼', '已複製',
    '找不到此頁面', '請檢查網址，或從指南中選擇其他主題。', '開啟使用指南'
  ),
  ja: labels(
    '本文へ移動', 'ライトテーマに切り替える', 'ダークテーマに切り替える', 'ガイドの目次', '展開または折りたたみ',
    'その他のオプション', 'ナビゲーションメニュー', 'このセクションへのリンク', 'コードをコピー', 'コピーしました',
    'ページが見つかりません', 'URL を確認するか、ガイドからトピックを選んでください。', 'ガイドを開く'
  ),
  ko: labels(
    '본문으로 건너뛰기', '밝은 테마로 전환', '어두운 테마로 전환', '가이드 목차', '펼치기 또는 접기',
    '추가 옵션', '탐색 메뉴', '이 섹션 링크', '코드 복사', '복사됨',
    '페이지를 찾을 수 없습니다', '주소를 확인하거나 가이드에서 다른 주제를 선택하세요.', '가이드 열기'
  ),
  ar: labels(
    'الانتقال إلى المحتوى', 'التبديل إلى المظهر الفاتح', 'التبديل إلى المظهر الداكن', 'محتويات الدليل', 'توسيع القسم أو طيّه',
    'خيارات إضافية', 'قائمة التنقّل', 'رابط إلى', 'نسخ الكود', 'تم النسخ',
    'الصفحة غير موجودة', 'تحقّق من العنوان أو اختر موضوعًا من الدليل.', 'فتح الدليل'
  ),
  es: labels(
    'Ir al contenido', 'Cambiar al tema claro', 'Cambiar al tema oscuro', 'Índice de la guía', 'Expandir o contraer',
    'Más opciones', 'Menú de navegación', 'Enlace a', 'Copiar código', 'Copiado',
    'Página no encontrada', 'Comprueba la dirección o elige un tema de la guía.', 'Abrir la guía'
  ),
  fr: labels(
    'Aller au contenu', 'Passer au thème clair', 'Passer au thème sombre', 'Sommaire du guide', 'Développer ou réduire',
    'Plus d’options', 'Menu de navigation', 'Lien vers', 'Copier le code', 'Copié',
    'Page introuvable', 'Vérifiez l’adresse ou choisissez une rubrique du guide.', 'Ouvrir le guide'
  ),
  de: labels(
    'Zum Inhalt springen', 'Zum hellen Design wechseln', 'Zum dunklen Design wechseln', 'Inhaltsverzeichnis', 'Ein- oder ausklappen',
    'Weitere Optionen', 'Navigationsmenü', 'Link zum Abschnitt', 'Code kopieren', 'Kopiert',
    'Seite nicht gefunden', 'Überprüfe die Adresse oder wähle ein Thema aus der Anleitung.', 'Anleitung öffnen'
  ),
  'pt-BR': labels(
    'Pular para o conteúdo', 'Mudar para o tema claro', 'Mudar para o tema escuro', 'Sumário do guia', 'Expandir ou recolher',
    'Mais opções', 'Menu de navegação', 'Link para', 'Copiar código', 'Copiado',
    'Página não encontrada', 'Confira o endereço ou escolha um tópico do guia.', 'Abrir o guia'
  ),
  it: labels(
    'Vai al contenuto', 'Passa al tema chiaro', 'Passa al tema scuro', 'Indice della guida', 'Espandi o comprimi',
    'Altre opzioni', 'Menu di navigazione', 'Link a', 'Copia codice', 'Copiato',
    'Pagina non trovata', 'Controlla l’indirizzo o scegli un argomento della guida.', 'Apri la guida'
  ),
  nl: labels(
    'Naar de inhoud', 'Overschakelen naar het lichte thema', 'Overschakelen naar het donkere thema', 'Inhoudsopgave', 'Uit- of inklappen',
    'Meer opties', 'Navigatiemenu', 'Link naar', 'Code kopiëren', 'Gekopieerd',
    'Pagina niet gevonden', 'Controleer het adres of kies een onderwerp in de handleiding.', 'Handleiding openen'
  ),
  pl: labels(
    'Przejdź do treści', 'Przełącz na jasny motyw', 'Przełącz na ciemny motyw', 'Spis treści poradnika', 'Rozwiń lub zwiń',
    'Więcej opcji', 'Menu nawigacji', 'Łącze do sekcji', 'Kopiuj kod', 'Skopiowano',
    'Nie znaleziono strony', 'Sprawdź adres lub wybierz temat z poradnika.', 'Otwórz poradnik'
  ),
  id: labels(
    'Lewati ke konten', 'Beralih ke tema terang', 'Beralih ke tema gelap', 'Daftar isi panduan', 'Perluas atau ciutkan',
    'Opsi lainnya', 'Menu navigasi', 'Tautan ke', 'Salin kode', 'Disalin',
    'Halaman tidak ditemukan', 'Periksa alamat atau pilih topik dari panduan.', 'Buka panduan'
  ),
  tr: labels(
    'İçeriğe geç', 'Açık temaya geç', 'Koyu temaya geç', 'Kılavuzun içindekiler', 'Genişlet veya daralt',
    'Diğer seçenekler', 'Gezinti menüsü', 'Bölüm bağlantısı', 'Kodu kopyala', 'Kopyalandı',
    'Sayfa bulunamadı', 'Adresi kontrol edin veya kılavuzdan bir konu seçin.', 'Kılavuzu aç'
  ),
  vi: labels(
    'Chuyển đến nội dung', 'Chuyển sang giao diện sáng', 'Chuyển sang giao diện tối', 'Mục lục hướng dẫn', 'Mở rộng hoặc thu gọn',
    'Tùy chọn khác', 'Trình đơn điều hướng', 'Liên kết đến', 'Sao chép mã', 'Đã sao chép',
    'Không tìm thấy trang', 'Hãy kiểm tra địa chỉ hoặc chọn một chủ đề trong hướng dẫn.', 'Mở hướng dẫn'
  ),
  ru: labels(
    'Перейти к содержимому', 'Включить светлую тему', 'Включить тёмную тему', 'Содержание руководства', 'Развернуть или свернуть раздел',
    'Другие параметры', 'Меню навигации', 'Ссылка на раздел', 'Копировать код', 'Скопировано',
    'Страница не найдена', 'Проверьте адрес или выберите тему в руководстве.', 'Открыть руководство'
  ),
  uk: labels(
    'Перейти до вмісту', 'Увімкнути світлу тему', 'Увімкнути темну тему', 'Зміст посібника', 'Розгорнути або згорнути розділ',
    'Інші параметри', 'Меню навігації', 'Посилання на розділ', 'Копіювати код', 'Скопійовано',
    'Сторінку не знайдено', 'Перевірте адресу або виберіть тему в посібнику.', 'Відкрити посібник'
  ),
  hi: labels(
    'मुख्य सामग्री पर जाएँ', 'लाइट थीम पर जाएँ', 'डार्क थीम पर जाएँ', 'गाइड की विषय-सूची', 'अनुभाग खोलें या समेटें',
    'अन्य विकल्प', 'नेविगेशन मेन्यू', 'इस अनुभाग का लिंक', 'कोड कॉपी करें', 'कॉपी हो गया',
    'पेज नहीं मिला', 'पता जाँचें या गाइड में कोई विषय चुनें।', 'गाइड खोलें'
  ),
  th: labels(
    'ข้ามไปยังเนื้อหา', 'เปลี่ยนเป็นธีมสว่าง', 'เปลี่ยนเป็นธีมมืด', 'สารบัญคู่มือ', 'ขยายหรือยุบหัวข้อ',
    'ตัวเลือกเพิ่มเติม', 'เมนูนำทาง', 'ลิงก์ไปยังหัวข้อ', 'คัดลอกโค้ด', 'คัดลอกแล้ว',
    'ไม่พบหน้านี้', 'ตรวจสอบที่อยู่หรือเลือกหัวข้อจากคู่มือ', 'เปิดคู่มือ'
  )
}

// The default theme exposes no configuration for these four accessible names.
// Bind them before Vue compiles the templates so server and client render the same text.
const navigationLabels = {
  VPSidebar: ['Sidebar Navigation', '{{ guideTheme.contents }}'],
  VPSidebarItem: ['aria-label="toggle section"', `:aria-label="guideTheme.toggleSection + ' ' + item.text" :aria-expanded="!collapsed"`],
  VPNavBarExtra: ['label="extra navigation"', ':label="guideTheme.moreOptions"'],
  VPNavBarHamburger: ['aria-label="mobile navigation"', ':aria-label="guideTheme.navigation"']
}

// VitePress moves the current language above the links. Keep it in its menu
// position without changing how the theme builds links to the current article.
function orderLanguages(source, component) {
  const title = component === 'VPNavBarExtra' ? 'trans-title' : 'title'
  return source
    .replace(`<p class="${title}">{{ currentLang.label }}</p>`, '')
    .replace('v-for="locale in localeLinks" :key="locale.link"', 'v-for="locale in menuLanguages" :key="locale.text"')
    .replace('<VPMenuLink :item="locale" />', `
      <p v-if="!locale.link" class="${title}" aria-current="true">{{ locale.text }}</p>
      <VPMenuLink v-else :item="locale" />`)
    .replace('<VPLink class="link" :href="locale.link">', `
      <strong v-if="!locale.link" class="link" aria-current="true">{{ locale.text }}</strong>
      <VPLink v-else class="link" :href="locale.link">`)
    .replace('</script>', `
import { computed as menuComputed } from 'vue'
const menuLanguages = menuComputed(() => {
  const items = [...localeLinks.value]
  const position = Object.keys(guideSite.value.locales).indexOf(guideLocale.value)
  items.splice(position, 0, { text: currentLang.value.label })
  return items
})
</script>`)
}

export const localizeNavigation = {
  name: 'guide-navigation-labels',
  enforce: 'pre',
  transform(source, id) {
    const component = /\/theme-default\/components\/(VP\w+)\.vue$/.exec(id)?.[1]
    const pair = navigationLabels[component]
    const menu = ['VPNavBarTranslations', 'VPNavBarExtra', 'VPNavScreenTranslations'].includes(component)
    if (!pair && !menu) return
    if (pair) source = source.replace(pair[0], pair[1])
    source = source.replace('</script>', `
import { useData as useGuideData } from 'vitepress'
const { theme: guideTheme, site: guideSite, localeIndex: guideLocale } = useGuideData()
</script>`)
    return menu ? orderLanguages(source, component) : source
  }
}

function pageLabels(env) {
  return ui[env.relativePath?.split('/')[0]] || ui.root
}

export function localizeMarkdown(md) {
  md.core.ruler.push('guide-heading-labels', state => {
    const { permalink } = pageLabels(state.env)
    for (const token of state.tokens) {
      if (token.type !== 'inline') continue
      for (const link of token.children) {
        if (link.type === 'link_open' && link.attrGet('class') === 'header-anchor') {
          link.attrSet('aria-label', permalink + ' ' + token.content)
        }
      }
    }
  })

  const { fence } = md.renderer.rules
  md.renderer.rules.fence = (tokens, idx, options, env, self) => {
    const { copyCode, copied } = pageLabels(env)
    const title = md.utils.escapeHtml(copyCode)
    const feedback = md.utils.escapeHtml(JSON.stringify(copied))
    return fence(tokens, idx, options, env, self).replace(
      '<button title="Copy Code" class="copy">',
      `<button title="${title}" class="copy" style="--vp-code-copy-copied-text-content:${feedback}">`
    )
  }
}
