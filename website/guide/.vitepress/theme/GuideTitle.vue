<script setup>
import { useData, withBase } from 'vitepress'

const { site, theme, localeIndex } = useData()
</script>

<template>
  <div class="guide-title">
    <a href="/" target="_self"><img :src="withBase('/windowtabs.svg')" alt="">{{ site.title }}</a>
    <span class="divider" aria-hidden="true"></span>
    <a class="docs" :href="withBase(localeIndex === 'root' ? '/' : '/' + localeIndex + '/')"
      :aria-label="theme.siteTitle" :title="theme.siteTitle">
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linejoin="round" aria-hidden="true">
        <path d="M12 6c-3-2-6-2-10-1v14c4-1 7-1 10 1 3-2 6-2 10-1V5c-4-1-7-1-10 1Zm0 0v14"/>
      </svg>
      <span>{{ theme.siteTitle }}</span>
    </a>
  </div>
</template>

<style scoped>
.guide-title { display: flex; align-items: center; gap: 10px; height: var(--vp-nav-height); font-weight: 600; white-space: nowrap; }
a { display: inline-flex; flex-shrink: 0; align-items: center; gap: 8px; }
a:hover, a:focus-visible { color: var(--vp-c-brand-1); }
img { height: var(--vp-nav-logo-height); }
.divider { height: 1em; border-inline-start: 1px solid var(--vp-c-divider); }
.docs { gap: 5px; font-size: 14px; }
@media (max-width: 459px) {
  .guide-title { gap: 6px; }
  .docs { padding: 8px 2px; }
  .docs span { display: none; }
}
/* On desktop both links share the fixed width of the sidebar. */
@media (min-width: 960px) {
  .guide-title {
    position: relative;
    flex-direction: column;
    align-items: flex-start;
    justify-content: center;
    padding-inline-start: 40px;
    gap: 2px;
    line-height: 20px;
  }
  img { position: absolute; inset-inline-start: 0; top: 50%; transform: translateY(-50%); height: 30px; }
  .divider, .docs svg { display: none; }
  .docs { font-size: 13px; font-weight: 500; }
  .docs:not(:hover, :focus-visible) { color: var(--vp-c-text-2); }
}
</style>
