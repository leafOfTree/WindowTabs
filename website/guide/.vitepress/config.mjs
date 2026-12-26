import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import sirv from 'sirv'
import { defineConfig } from 'vitepress'
import search from './search.mjs'
import { ui, localizeNavigation, localizeMarkdown } from './ui.mjs'
import { homepage } from '../homepage.mjs'

// Most sidebar entries use the article heading.
const sections = [
  [['Getting started', '快速上手', 'はじめに', '시작하기', 'الخطوات الأولى', '快速入門', 'Primeros pasos', 'Premiers pas', 'Erste Schritte', 'Primeiros passos', 'Primi passi', 'Aan de slag', 'Pierwsze kroki', 'Langkah awal', 'İlk adımlar', 'Bắt đầu', 'Начало работы', 'Початок роботи', 'शुरुआत करें', 'เริ่มต้นใช้งาน'], ['install', 'index', 'appearance', 'app-tabs', 'faq']],
  [['Windows and tabs', '管理窗口和标签', 'ウィンドウとタブ', '창 및 탭 관리', 'النوافذ وعلامات التبويب', '管理視窗與分頁', 'Ventanas y pestañas', 'Fenêtres et onglets', 'Fenster und Tabs', 'Janelas e abas', 'Finestre e schede', 'Vensters en tabbladen', 'Okna i karty', 'Jendela dan tab', 'Pencereler ve sekmeler', 'Cửa sổ và thẻ', 'Окна и вкладки', 'Вікна й вкладки', 'विंडो और टैब', 'หน้าต่างและแท็บ'], ['tabs', 'edit', 'split', 'search', 'taskbar']],
  [['Automation', '自动整理', '自動整理', '자동 정리', 'التنظيم التلقائي', '自動整理', 'Automatización', 'Automatisation', 'Automatisierung', 'Automação', 'Automazione', 'Automatisering', 'Automatyzacja', 'Otomatisasi', 'Otomasyon', 'Tự động hóa', 'Автоматизация', 'Автоматизація', 'अपने आप व्यवस्थित करें', 'จัดระเบียบอัตโนมัติ'], ['auto-group', 'rules', 'workspace', 'backup']],
  [['Commands and shortcuts', '命令与快捷键', 'コマンドとショートカット', '명령 및 단축키', 'الأوامر والاختصارات', '命令與快速鍵', 'Comandos y atajos', 'Commandes et raccourcis', 'Befehle und Tastenkürzel', 'Comandos e atalhos', 'Comandi e scorciatoie', 'Opdrachten en sneltoetsen', 'Polecenia i skróty', 'Perintah dan pintasan', 'Komutlar ve kısayollar', 'Lệnh và phím tắt', 'Команды и сочетания клавиш', 'Команди та сполучення клавіш', 'कमांड और शॉर्टकट', 'คำสั่งและแป้นพิมพ์ลัด'], ['palette', 'shortcuts', 'gestures', 'cli', 'commands']]
]

function sidebar(prefix, localeIndex) {
  return sections.map(([labels, pages]) => ({
    text: labels[localeIndex],
    collapsed: false,
    items: pages.map(page => {
      const source = new URL(`..${prefix}${page}.md`, import.meta.url)
      const title = page === 'rules'
        ? ['Cross-app group rules', '跨应用分组规则', 'アプリ間のグループ化ルール', '앱 간 그룹 규칙', 'قواعد تجميع نوافذ التطبيقات', '跨應用程式分組規則', 'Reglas para agrupar aplicaciones', 'Regrouper plusieurs applications', 'App-übergreifende Regeln', 'Regras entre aplicativos', 'Regole tra app', 'Regels voor meerdere apps', 'Reguły dla wielu aplikacji', 'Aturan lintas aplikasi', 'Uygulamalar arası kurallar', 'Quy tắc nhóm ứng dụng', 'Правила для разных приложений', 'Правила для різних програм', 'अलग-अलग ऐप को समूह में रखने के नियम', 'กฎกลุ่มหลายแอป'][localeIndex]
        : readFileSync(source, 'utf8').match(/^# (.+)$/m)[1].trim()
      return { text: title, link: prefix + (page === 'index' ? '' : page) }
    })
  }))
}

export default defineConfig({
  title: 'WindowTabs',
  description: 'WindowTabs user guide',
  base: '/guide/',
  sitemap: { hostname: 'https://windowtabs.app/guide/' },
  markdown: { config: localizeMarkdown },
  vite: {
    resolve: { alias: [{ find: './VPNavBarTitle.vue', replacement: fileURLToPath(new URL('./theme/GuideTitle.vue', import.meta.url)) }] },
    plugins: [localizeNavigation, {
      name: 'local-homepage',
      configureServer(server) {
        const assets = sirv(fileURLToPath(new URL('../../assets/', import.meta.url)), { dev: true })
        server.middlewares.use('/assets', assets)
        server.middlewares.use((req, res, next) => {
          if (req.url?.split('?')[0] !== '/') return next()
          res.setHeader('Content-Type', 'text/html; charset=utf-8')
          res.end(homepage())
        })
      }
    }]
  },
  head: [
    ['link', { rel: 'icon', href: '/assets/site/favicon-32.png', type: 'image/png', sizes: '32x32' }],
    ['link', { rel: 'icon', href: '/assets/site/favicon-16.png', type: 'image/png', sizes: '16x16' }],
    ['link', { rel: 'icon', href: '/assets/site/favicon-96.png', type: 'image/png', sizes: '96x96' }],
    ['link', { rel: 'icon', href: '/assets/site/favicon-48.png', type: 'image/png', sizes: '48x48' }],
    ['link', { rel: 'apple-touch-icon', href: '/assets/site/apple-touch-icon.png', sizes: '180x180' }]
  ],
  // Menu order follows the homepage. Sidebar indices refer to the section labels above.
  locales: {
    "root": {
      "label": "English",
      "lang": "en",
      "themeConfig": {
        ...ui["root"],
        "siteTitle": "Docs",
        "sidebar": sidebar('/', 0),
        "sidebarMenuLabel": "Menu",
        "langMenuLabel": "Change language",
        "darkModeSwitchLabel": "Appearance",
        "returnToTopLabel": "Return to top"
      }
    },
    "zh": {
      "label": "简体中文",
      "lang": "zh-Hans",
      "themeConfig": {
        ...ui["zh"],
        "siteTitle": "使用指南",
        "sidebar": sidebar('/zh/', 1),
        "sidebarMenuLabel": "目录",
        "langMenuLabel": "切换语言",
        "darkModeSwitchLabel": "外观",
        "returnToTopLabel": "返回顶部"
      }
    },
    "zh-Hant": {
      "label": "繁體中文",
      "lang": "zh-Hant",
      "themeConfig": {
        ...ui["zh-Hant"],
        "siteTitle": "使用指南",
        "sidebar": sidebar('/zh-Hant/', 5),
        "sidebarMenuLabel": "目錄",
        "langMenuLabel": "切換語言",
        "darkModeSwitchLabel": "外觀",
        "returnToTopLabel": "回到頁首"
      }
    },
    "ja": {
      "label": "日本語",
      "lang": "ja",
      "themeConfig": {
        ...ui["ja"],
        "siteTitle": "ガイド",
        "sidebar": sidebar('/ja/', 2),
        "sidebarMenuLabel": "メニュー",
        "langMenuLabel": "言語を変更",
        "darkModeSwitchLabel": "外観",
        "returnToTopLabel": "先頭に戻る"
      }
    },
    "ar": {
      "label": "العربية",
      "lang": "ar",
      "dir": "rtl",
      "themeConfig": {
        ...ui["ar"],
        "siteTitle": "الدليل",
        "sidebar": sidebar('/ar/', 4),
        "sidebarMenuLabel": "القائمة",
        "langMenuLabel": "تغيير اللغة",
        "darkModeSwitchLabel": "المظهر",
        "returnToTopLabel": "العودة إلى الأعلى"
      }
    },
    "ko": {
      "label": "한국어",
      "lang": "ko",
      "themeConfig": {
        ...ui["ko"],
        "siteTitle": "가이드",
        "sidebar": sidebar('/ko/', 3),
        "sidebarMenuLabel": "메뉴",
        "langMenuLabel": "언어 변경",
        "darkModeSwitchLabel": "화면 모드",
        "returnToTopLabel": "맨 위로"
      }
    },
    "id": {
      "label": "Bahasa Indonesia",
      "lang": "id",
      "themeConfig": {
        ...ui["id"],
        "siteTitle": "Panduan",
        "sidebar": sidebar('/id/', 13),
        "sidebarMenuLabel": "Menu",
        "langMenuLabel": "Ganti bahasa",
        "darkModeSwitchLabel": "Tampilan",
        "returnToTopLabel": "Kembali ke atas"
      }
    },
    "de": {
      "label": "Deutsch",
      "lang": "de",
      "themeConfig": {
        ...ui["de"],
        "siteTitle": "Dokumentation",
        "sidebar": sidebar('/de/', 8),
        "sidebarMenuLabel": "Menü",
        "langMenuLabel": "Sprache wechseln",
        "darkModeSwitchLabel": "Darstellung",
        "returnToTopLabel": "Nach oben"
      }
    },
    "es": {
      "label": "Español",
      "lang": "es",
      "themeConfig": {
        ...ui["es"],
        "siteTitle": "Documentación",
        "sidebar": sidebar('/es/', 6),
        "sidebarMenuLabel": "Menú",
        "langMenuLabel": "Cambiar de idioma",
        "darkModeSwitchLabel": "Apariencia",
        "returnToTopLabel": "Volver arriba"
      }
    },
    "fr": {
      "label": "Français",
      "lang": "fr",
      "themeConfig": {
        ...ui["fr"],
        "siteTitle": "Documentation",
        "sidebar": sidebar('/fr/', 7),
        "sidebarMenuLabel": "Menu",
        "langMenuLabel": "Changer de langue",
        "darkModeSwitchLabel": "Apparence",
        "returnToTopLabel": "Retour en haut"
      }
    },
    "it": {
      "label": "Italiano",
      "lang": "it",
      "themeConfig": {
        ...ui["it"],
        "siteTitle": "Documentazione",
        "sidebar": sidebar('/it/', 10),
        "sidebarMenuLabel": "Menu",
        "langMenuLabel": "Cambia lingua",
        "darkModeSwitchLabel": "Aspetto",
        "returnToTopLabel": "Torna in alto"
      }
    },
    "nl": {
      "label": "Nederlands",
      "lang": "nl",
      "themeConfig": {
        ...ui["nl"],
        "siteTitle": "Documentatie",
        "sidebar": sidebar('/nl/', 11),
        "sidebarMenuLabel": "Menu",
        "langMenuLabel": "Taal wijzigen",
        "darkModeSwitchLabel": "Weergave",
        "returnToTopLabel": "Terug naar boven"
      }
    },
    "pl": {
      "label": "Polski",
      "lang": "pl",
      "themeConfig": {
        ...ui["pl"],
        "siteTitle": "Dokumentacja",
        "sidebar": sidebar('/pl/', 12),
        "sidebarMenuLabel": "Menu",
        "langMenuLabel": "Zmień język",
        "darkModeSwitchLabel": "Wygląd",
        "returnToTopLabel": "Wróć na górę"
      }
    },
    "pt-BR": {
      "label": "Português (Brasil)",
      "lang": "pt-BR",
      "themeConfig": {
        ...ui["pt-BR"],
        "siteTitle": "Documentação",
        "sidebar": sidebar('/pt-BR/', 9),
        "sidebarMenuLabel": "Menu",
        "langMenuLabel": "Alterar idioma",
        "darkModeSwitchLabel": "Aparência",
        "returnToTopLabel": "Voltar ao topo"
      }
    },
    "vi": {
      "label": "Tiếng Việt",
      "lang": "vi",
      "themeConfig": {
        ...ui["vi"],
        "siteTitle": "Tài liệu",
        "sidebar": sidebar('/vi/', 15),
        "sidebarMenuLabel": "Danh mục",
        "langMenuLabel": "Đổi ngôn ngữ",
        "darkModeSwitchLabel": "Giao diện",
        "returnToTopLabel": "Về đầu trang"
      }
    },
    "tr": {
      "label": "Türkçe",
      "lang": "tr",
      "themeConfig": {
        ...ui["tr"],
        "siteTitle": "Belgeler",
        "sidebar": sidebar('/tr/', 14),
        "sidebarMenuLabel": "Menü",
        "langMenuLabel": "Dili değiştir",
        "darkModeSwitchLabel": "Görünüm",
        "returnToTopLabel": "Başa dön"
      }
    },
    "ru": {
      "label": "Русский",
      "lang": "ru",
      "themeConfig": {
        ...ui["ru"],
        "siteTitle": "Документация",
        "sidebar": sidebar('/ru/', 16),
        "sidebarMenuLabel": "Меню",
        "langMenuLabel": "Выбрать язык",
        "darkModeSwitchLabel": "Оформление",
        "returnToTopLabel": "Наверх"
      }
    },
    "uk": {
      "label": "Українська",
      "lang": "uk",
      "themeConfig": {
        ...ui["uk"],
        "siteTitle": "Документація",
        "sidebar": sidebar('/uk/', 17),
        "sidebarMenuLabel": "Меню",
        "langMenuLabel": "Вибрати мову",
        "darkModeSwitchLabel": "Оформлення",
        "returnToTopLabel": "Нагору"
      }
    },
    "hi": {
      "label": "हिन्दी",
      "lang": "hi",
      "themeConfig": {
        ...ui["hi"],
        "siteTitle": "दस्तावेज़",
        "sidebar": sidebar('/hi/', 18),
        "sidebarMenuLabel": "मेन्यू",
        "langMenuLabel": "भाषा बदलें",
        "darkModeSwitchLabel": "थीम",
        "returnToTopLabel": "ऊपर जाएँ"
      }
    },
    "th": {
      "label": "ไทย",
      "lang": "th",
      "themeConfig": {
        ...ui["th"],
        "siteTitle": "คู่มือ",
        "sidebar": sidebar('/th/', 19),
        "sidebarMenuLabel": "เมนู",
        "langMenuLabel": "เปลี่ยนภาษา",
        "darkModeSwitchLabel": "ธีม",
        "returnToTopLabel": "กลับขึ้นด้านบน"
      }
    }
  },
  themeConfig: {
    aside: false,
    outline: false,
    search,
    logo: { src: '/windowtabs.svg', alt: '' },
    socialLinks: [{ icon: 'github', link: 'https://github.com/leafOfTree/WindowTabs', ariaLabel: 'WindowTabs · GitHub' }],
    docFooter: { prev: false, next: false }
  }
})
