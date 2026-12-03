<script setup>
defineProps({
  mode: String,
  page: String,
  labels: Array,
  caption: String
})
</script>

<template>
  <figure class="rule-settings">
    <div class="sheet" aria-hidden="true">
      <strong class="page">{{ page }}</strong>
      <template v-if="mode === 'auto'">
        <div class="app-grid">
          <span v-for="label in labels" :key="label" class="column">{{ label }}</span>
          <bdi>explorer.exe</bdi><span class="check">✓</span><span class="check highlight">✓</span>
          <bdi>notepad.exe</bdi><span class="check">✓</span><span class="check"></span>
        </div>
      </template>
      <template v-else>
        <div class="section"><strong>{{ labels[0] }}</strong><span class="add">{{ labels[1] }}</span></div>
        <div class="members">
          <span class="chip chosen"><bdi>notepad.exe</bdi> ▾</span>
          <span class="chip"><bdi>explorer.exe</bdi> ▾</span>
          <span class="plus">+</span>
        </div>
        <div class="choices">
          <span v-for="label in labels.slice(2)" :key="label">{{ label }}…</span>
        </div>
      </template>
    </div>
    <figcaption>{{ caption }}</figcaption>
  </figure>
</template>

<style scoped>
.rule-settings { margin: 24px 0; }
.sheet { padding: 18px; border-radius: 12px; background: var(--vp-c-bg-soft); font-size: 14px; line-height: 1.5; }
.page { display: block; margin-bottom: 14px; font-size: 18px; }
.app-grid { display: grid; grid-template-columns: minmax(90px, 1.5fr) 1fr 1fr; align-items: center; gap: 12px 6px; }
.column { color: var(--vp-c-text-2); }
.column:not(:first-child) { text-align: center; }
.check { justify-self: center; display: grid; place-content: center; width: 17px; height: 17px; border: 1px solid var(--vp-c-text-3); border-radius: 4px; }
.highlight, .chosen { color: var(--vp-c-brand-1); outline: 2px solid currentColor; }
.section, .members { display: flex; align-items: center; flex-wrap: wrap; gap: 8px; }
.section { justify-content: space-between; }
.chip, .add, .plus { padding: 3px 8px; border-radius: 5px; background: var(--vp-c-default-soft); }
.members { margin-top: 8px; padding: 10px; background: var(--vp-c-bg); border-radius: 5px; }
.choices { width: fit-content; margin-inline-start: 10px; padding: 5px 12px; border-radius: 5px; background: var(--vp-c-bg); border: 1px solid var(--vp-c-divider); }
.choices span { display: block; padding: 2px 0; }
figcaption { margin-block-start: 8px; text-align: center; font-size: 14px; color: var(--vp-c-text-2); }
</style>
