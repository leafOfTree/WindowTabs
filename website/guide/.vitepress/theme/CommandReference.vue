<script setup>
import { computed, ref } from 'vue'
import { searchTerm } from '../searchTerm.mjs'

const props = defineProps({ rows: Array, labels: Array })
const query = ref('')
const copied = ref('')
const categories = ['TabCommands', 'GroupCommands', 'SplitCommands', 'WorkspaceCommands', 'SettingsCommands', 'AppCommands']
const groups = computed(() => {
  const words = searchTerm(query.value).trim().split(/\s+/)
  const matches = props.rows.filter(row => {
    const text = searchTerm([row.name, row.id, row.keywords, row.description].join(' '))
    return words.every(word => text.includes(word))
  })
  return categories.map((category, index) => ({
    category, title: props.labels[4 + index], rows: matches.filter(row => row.category === category)
  })).filter(group => group.rows.length)
})
async function copyId(id, event) {
  const code = event.currentTarget.querySelector('code')
  try {
    await navigator.clipboard.writeText(id)
    copied.value = id
  } catch {
    const range = document.createRange()
    range.selectNodeContents(code)
    const selection = window.getSelection()
    selection.removeAllRanges()
    selection.addRange(range)
  }
}
</script>

<template>
  <label class="search">{{ labels[0] }}
    <input v-model="query" type="search" autocomplete="off">
  </label>
  <p v-if="!groups.length" role="status">{{ labels[1] }}</p>
  <section v-for="group in groups" :key="group.category">
    <h2 :id="group.category">{{ group.title }}</h2>
    <dl>
      <div v-for="row in group.rows" :key="row.id" class="entry">
        <dt :id="row.id">{{ row.name }}</dt>
        <dd class="description">{{ row.description }}</dd>
        <dd class="actions">
          <button type="button" :title="labels[2]" :aria-label="labels[2] + ' ' + row.id" @click="copyId(row.id, $event)">
            <code dir="ltr">{{ row.id }}</code>
            <span aria-live="polite">{{ copied === row.id ? labels[3] : '⧉' }}</span>
          </button>
        </dd>
      </div>
    </dl>
  </section>
</template>

<style scoped>
.search { display: grid; gap: 6px; font-weight: 600; }
input { padding: 8px 12px; border: 1px solid var(--vp-c-divider); border-radius: 6px; background: var(--vp-c-bg-alt); }
.entry { padding-block: 12px; border-bottom: 1px solid var(--vp-c-divider); }
dt { font-weight: 600; }
dl { container-type: inline-size; }
dd { margin: 0; }
.description { color: var(--vp-c-text-2); }
.actions { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 12px; margin-block-start: 4px; }
@container (min-width: 34rem) {
  .entry { display: grid; grid-template-columns: minmax(0, 1fr) fit-content(48%); gap: 2px 20px; }
  .description { grid-column: 1; }
  .actions { grid-area: 1 / 2 / 3 / 3; align-self: center; justify-content: flex-end; margin: 0; }
}
button { display: inline-flex; align-items: center; gap: 4px; }
button:hover { color: var(--vp-c-brand-1); }
input:focus-visible, button:focus-visible { outline: 2px solid var(--vp-c-brand-1); }
</style>
