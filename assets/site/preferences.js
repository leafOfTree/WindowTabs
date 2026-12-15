const page = document.getElementById('wt-claude');
const textEntries = [];
const walker = document.createTreeWalker(page, NodeFilter.SHOW_TEXT);
while (walker.nextNode()) {
  const node = walker.currentNode;
  const original = node.data;
  const key = original.trim();
  if (key && !node.parentElement.closest('style, script, [data-language]:not([data-language=auto])')) textEntries.push({node, original, key});
}
const labels = Array.from(page.querySelectorAll('[aria-label]'), el => [el, el.ariaLabel]);
const illustrationKeys = ['Bring related windows together','Switch with familiar tabs','Work side by side','Auto-group new windows','Keep apps together by rule','Restore a familiar layout'];
const illustrationLabels = Array.from(page.querySelectorAll('.core-illustrations img,.concept-art img'), img => [img,img.alt]);
const description = document.querySelector('meta[name="description"]');
const originalDescription = description.content;
const descriptions = {zh:'将桌面窗口归组为标签页，并排工作，随时恢复工作区布局。',ja:'デスクトップのウィンドウをタブにまとめ、並べて作業し、いつもの配置を保存できます。',ko:'데스크톱 창을 탭으로 묶고 나란히 작업하며 익숙한 배치를 저장하세요.',ar:'اجمع نوافذ سطح المكتب في تبويبات واعمل جنبًا إلى جنب واحفظ ترتيب نوافذك.'};

const themeSwitch = document.querySelector('#site-theme');
const picker = document.querySelector('.language-picker');
const trigger = picker.querySelector('summary');
const choices = picker.querySelectorAll('[data-language]');
const languages = new Set(Array.from(choices, choice => choice.dataset.language).filter(code => code !== 'auto'));
const guidePaths = new Map(Array.from(choices, choice => [choice.dataset.language, choice.dataset.guide]));
const embeddedLocales = document.getElementById('site-locales');
const dictionaries = new Map(embeddedLocales ? Object.entries(JSON.parse(embeddedLocales.textContent)) : []);
let strings = {};
let preference = 'auto';
let request = 0;

function translate(key) {
  return strings[key] ?? key;
}

function matchLanguage(tag) {
  const [base, ...parts] = (tag || '').toLowerCase().split('-');
  if (base === 'zh') return !parts.includes('hans') && parts.some(p => ['hant','tw','hk','mo','cht'].includes(p)) ? 'zh-Hant' : 'zh';
  if (base === 'pt') return 'pt-BR';
  return languages.has(base) ? base : null;
}
function applyTheme(dark) {
  document.documentElement.dataset.theme = dark ? 'dark' : 'light';
  themeSwitch.setAttribute('aria-checked', String(dark));
}
async function applyLanguage() {
  const version = ++request;
  const selected = preference === 'auto'
    ? [...(navigator.languages || []), navigator.language].map(matchLanguage).find(Boolean) || 'en'
    : preference;
  let language = selected;
  // The source index.html can also be served directly without the site build.
  if (!embeddedLocales && selected !== 'en' && !dictionaries.has(selected)) {
    try {
      const response = await fetch('assets/site/locales/' + selected + '.json');
      if (!response.ok) throw new Error(String(response.status));
      dictionaries.set(selected, await response.json());
    } catch {
      language = 'en';
    }
  }
  if (version !== request) return;
  strings = dictionaries.get(language) || {};
  for (const choice of choices) choice.setAttribute('aria-pressed', String(choice.dataset.language === preference));
  document.getElementById('guide-link').href = guidePaths.get(language) || 'guide/';
  document.documentElement.lang = language === 'zh' ? 'zh-Hans' : language;
  document.documentElement.dir = language === 'ar' ? 'rtl' : 'ltr';
  for (const {node, original, key} of textEntries) node.data = original.replace(key, () => translate(key));
  for (const [el, key] of labels) el.ariaLabel = translate(key);
  illustrationLabels.forEach(([img, original], i) => { img.alt = language === 'en' ? original : translate(illustrationKeys[i]); });
  document.title = 'WindowTabs — ' + translate('Browser-style tabs for your desktop windows');
  description.content = descriptions[language] || (language === 'en' ? originalDescription : translate('Browser-style tabs for your desktop windows'));
  themeSwitch.title = translate('Dark mode');
  document.dispatchEvent(new Event('site-languagechange'));
}
try {
  const saved = localStorage.getItem('site-language');
  if (languages.has(saved)) preference = saved;
} catch { /* Storage may be disabled. */ }
let closeTimer;
picker.addEventListener('pointerenter', event => {
  clearTimeout(closeTimer);
  if (event.pointerType === 'mouse') picker.open = true;
});
picker.addEventListener('pointerleave', event => {
  if (event.pointerType === 'mouse' && !picker.querySelector(':focus-visible')) {
    closeTimer = setTimeout(() => { picker.open = false; }, 160);
  }
});
picker.addEventListener('focusin', () => clearTimeout(closeTimer));
picker.addEventListener('focusout', event => {
  if (!picker.contains(event.relatedTarget)) picker.open = false;
});
document.addEventListener('pointerdown', event => {
  if (!picker.contains(event.target)) picker.open = false;
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && picker.open) {
    if (picker.contains(document.activeElement)) trigger.focus();
    picker.open = false;
  }
});
for (const choice of choices) {
  choice.addEventListener('click', () => {
    preference = choice.dataset.language;
    try { localStorage.setItem('site-language', preference); } catch { /* Apply for this visit. */ }
    applyLanguage();
    trigger.focus();
    picker.open = false;
  });
}
applyTheme(matchMedia('(prefers-color-scheme: dark)').matches);
applyLanguage();
document.getElementById('guide-link').addEventListener('click', () => {
  try { localStorage.setItem('vitepress-theme-appearance', document.documentElement.dataset.theme); } catch { /* Storage may be disabled. */ }
});
themeSwitch.addEventListener('click', () => applyTheme(themeSwitch.getAttribute('aria-checked') !== 'true'));
window.addEventListener('languagechange', () => { if (preference === 'auto') applyLanguage(); });
