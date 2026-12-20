<script setup>
import auto from './screenshots/explorer-auto-group.png'
import cross from './screenshots/cross-app-conditions.png'
import edit from './screenshots/edit-groups.png'

defineProps({ kind: { type: String, required: true }, caption: { type: String, required: true } })
const images = { auto, cross, edit }
</script>

<template>
  <figure class="guide-screenshot">
    <img :src="images[kind]" alt="" loading="lazy">
    <figcaption>{{ caption }}</figcaption>
  </figure>
</template>

<style scoped>
.guide-screenshot { margin: 24px 0; }
img { display: block; width: 100%; height: auto; border-radius: 8px; }
figcaption { margin-block-start: 8px; text-align: center; font-size: 14px; color: var(--vp-c-text-2); }
</style>
