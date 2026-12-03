import DefaultTheme from 'vitepress/theme'
import ProductDemo from './ProductDemo.vue'
import GuideDiagram from './GuideDiagram.vue'
import RuleSettings from './RuleSettings.vue'
import './style.css'

export default {
  extends: DefaultTheme,
  enhanceApp({ app }) {
    app.component('ProductDemo', ProductDemo)
    app.component('GuideDiagram', GuideDiagram)
    app.component('RuleSettings', RuleSettings)
  }
}
