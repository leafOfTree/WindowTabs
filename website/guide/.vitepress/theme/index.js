import DefaultTheme from 'vitepress/theme'
import { useData } from 'vitepress'
import { onMounted, onUnmounted, watchPostEffect } from 'vue'
import ProductDemo from './ProductDemo.vue'
import GuideDiagram from './GuideDiagram.vue'
import GuideScreenshot from './GuideScreenshot.vue'
import './style.css'

export default {
  extends: DefaultTheme,
  setup() {
    const { page, site, theme } = useData()
    // Opening a shared link or going back should leave the homepage preference alone.
    function rememberLanguage(event) {
      if (event.button !== 0 || event.ctrlKey || event.shiftKey || event.altKey || event.metaKey) return
      const link = event.target.closest?.('.VPNavBarTranslations a, .VPNavBarExtra .translations a, .VPNavScreenTranslations a')
      if (!link || link.origin !== location.origin || !link.pathname.startsWith(site.value.base)) return
      const folder = link.pathname.slice(site.value.base.length).split('/')[0]
      const locale = Object.hasOwn(site.value.locales, folder) ? folder : 'en'
      try { localStorage.setItem('site-language', locale) } catch { /* Storage may be disabled. */ }
    }
    function closeSearch(event) {
      if (event.key !== 'Escape' || !(event.target instanceof Element)) return
      const close = event.target.closest('.VPLocalSearchBox')?.querySelector('.back-button')
      if (!close) return

      // Handle Escape before the focus trap can move focus out of the dialog.
      event.stopPropagation()
      if (event.isComposing || event.keyCode === 229) return
      event.preventDefault()
      close.click()
    }
    onMounted(() => {
      // VitePress shares one static 404 page across all guide languages.
      watchPostEffect(() => {
        if (!page.value.isNotFound) return
        const { title, quote } = theme.value.notFound
        document.title = `404 · ${title} | ${site.value.title}`
        document.querySelector('meta[name="description"]')?.setAttribute('content', quote)
      })
      window.addEventListener('keydown', closeSearch, true)
      window.addEventListener('click', rememberLanguage, true)
    })
    onUnmounted(() => {
      window.removeEventListener('keydown', closeSearch, true)
      window.removeEventListener('click', rememberLanguage, true)
    })
  },
  enhanceApp({ app }) {
    app.component('ProductDemo', ProductDemo)
    app.component('GuideDiagram', GuideDiagram)
    app.component('GuideScreenshot', GuideScreenshot)
  }
}
