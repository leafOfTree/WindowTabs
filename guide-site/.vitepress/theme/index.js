import DefaultTheme from 'vitepress/theme'
import { onMounted, onUnmounted } from 'vue'
import ProductDemo from './ProductDemo.vue'
import GuideDiagram from './GuideDiagram.vue'
import GuideScreenshot from './GuideScreenshot.vue'
import './style.css'

export default {
  extends: DefaultTheme,
  setup() {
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
    onMounted(() => window.addEventListener('keydown', closeSearch, true))
    onUnmounted(() => window.removeEventListener('keydown', closeSearch, true))
  },
  enhanceApp({ app }) {
    app.component('ProductDemo', ProductDemo)
    app.component('GuideDiagram', GuideDiagram)
    app.component('GuideScreenshot', GuideScreenshot)
  }
}
