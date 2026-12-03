import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import sirv from 'sirv'
import { defineConfig } from 'vitepress'
import search from './search.mjs'

// Most sidebar entries use the article heading.
const sections = [
  [['Getting started', '快速上手', 'はじめに', '시작하기', 'الخطوات الأولى'], ['install', 'index', 'appearance', 'app-tabs', 'faq']],
  [['Windows and tabs', '管理窗口和标签', 'ウィンドウとタブ', '창 및 탭 관리', 'إدارة النوافذ والتبويبات'], ['tabs', 'edit', 'split', 'search', 'taskbar']],
  [['Automation', '自动整理', '自動整理', '자동 정리', 'التنظيم التلقائي'], ['auto-group', 'rules', 'workspace', 'backup']],
  [['Commands and shortcuts', '命令与快捷键', 'コマンドとショートカット', '명령 및 단축키', 'الأوامر والاختصارات'], ['palette', 'shortcuts', 'gestures', 'cli', 'commands']]
]

function sidebar(prefix, localeIndex) {
  return sections.map(([labels, pages]) => ({
    text: labels[localeIndex],
    collapsed: false,
    items: pages.map(page => {
      const source = new URL(`..${prefix}${page}.md`, import.meta.url)
      const title = page === 'rules'
        ? ['Cross-app group rules', '跨应用分组规则', 'アプリ間のグループ化ルール', '앱 간 그룹 규칙', 'قواعد التجميع بين التطبيقات'][localeIndex]
        : readFileSync(source, 'utf8').match(/^# (.+)$/m)[1].trim()
      return { text: title, link: prefix + (page === 'index' ? '' : page) }
    })
  }))
}

export default defineConfig({
  title: 'WindowTabs',
  base: '/guide/',
  vite: {
    resolve: { alias: [{ find: './VPNavBarTitle.vue', replacement: fileURLToPath(new URL('./theme/GuideTitle.vue', import.meta.url)) }] },
    plugins: [{
      name: 'local-homepage',
      configureServer(server) {
        const root = fileURLToPath(new URL('../../', import.meta.url))
        const home = sirv(root, { dev: true })
        const assets = sirv(fileURLToPath(new URL('../../assets/', import.meta.url)), { dev: true })
        server.middlewares.use('/assets', assets)
        server.middlewares.use((req, res, next) => {
          if (req.url?.split('?')[0] === '/') home(req, res, next)
          else next()
        })
      }
    }]
  },
  head: [['link', { rel: 'icon', href: '/guide/windowtabs.svg', type: 'image/svg+xml' }]],
  locales: {
    "root": {
      "label": "English",
      "lang": "en",
      "themeConfig": {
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
        "siteTitle": "文档",
        "sidebar": sidebar('/zh/', 1),
        "sidebarMenuLabel": "目录",
        "langMenuLabel": "切换语言",
        "darkModeSwitchLabel": "外观",
        "returnToTopLabel": "返回顶部"
      }
    },
    "ja": {
      "label": "日本語",
      "lang": "ja",
      "themeConfig": {
        "siteTitle": "ガイド",
        "sidebar": sidebar('/ja/', 2),
        "sidebarMenuLabel": "メニュー",
        "langMenuLabel": "言語を変更",
        "darkModeSwitchLabel": "外観",
        "returnToTopLabel": "先頭に戻る"
      }
    },
    "ko": {
      "label": "한국어",
      "lang": "ko",
      "themeConfig": {
        "siteTitle": "가이드",
        "sidebar": sidebar('/ko/', 3),
        "sidebarMenuLabel": "메뉴",
        "langMenuLabel": "언어 변경",
        "darkModeSwitchLabel": "화면 모드",
        "returnToTopLabel": "맨 위로"
      }
    },
    "ar": {
      "label": "العربية",
      "lang": "ar",
      "dir": "rtl",
      "themeConfig": {
        "siteTitle": "الدليل",
        "sidebar": sidebar('/ar/', 4),
        "sidebarMenuLabel": "القائمة",
        "langMenuLabel": "تغيير اللغة",
        "darkModeSwitchLabel": "المظهر",
        "returnToTopLabel": "العودة إلى الأعلى"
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
