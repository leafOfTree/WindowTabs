import { readFileSync } from 'node:fs'

function translations(buttonText, displayDetails, resetButtonTitle, backButtonTitle, noResultsText, selectText, navigateText, closeText, up, down) {
  return { translations: {
    button: { buttonText, buttonAriaLabel: buttonText },
    modal: { displayDetails, resetButtonTitle, backButtonTitle, noResultsText, footer: {
      selectText, navigateText, closeText, selectKeyAriaLabel: 'Enter',
      navigateUpKeyAriaLabel: up, navigateDownKeyAriaLabel: down, closeKeyAriaLabel: 'Esc'
    } }
  } }
}

export default {
  provider: 'local',
  options: {
    locales: {
      zh: translations('搜索文档', '显示详细内容', '清空搜索', '返回', '没有找到相关内容', '选择', '切换', '关闭', '上箭头', '下箭头'),
      ja: translations('ドキュメントを検索', '詳細を表示', '検索をクリア', '戻る', '検索結果がありません', '選択', '移動', '閉じる', '上矢印', '下矢印'),
      ko: translations('문서 검색', '자세히 보기', '검색어 지우기', '뒤로', '검색 결과가 없습니다', '선택', '이동', '닫기', '위쪽 화살표', '아래쪽 화살표'),
      ar: translations('بحث في الدليل', 'عرض التفاصيل', 'مسح البحث', 'رجوع', 'لا توجد نتائج', 'اختيار', 'تنقّل', 'إغلاق', 'السهم لأعلى', 'السهم لأسفل')
    },
    miniSearch: {
      options: {
        // VitePress serializes this function so indexing and browser queries use the same boundaries.
        tokenize(text) {
          if (typeof Intl.Segmenter === 'function' && /[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}]/u.test(text)) {
            const segmenter = new Intl.Segmenter('ja', { granularity: 'word' })
            return Array.from(segmenter.segment(text)).filter(word => word.isWordLike).map(word => word.segment)
          }
          return text.match(/[\p{L}\p{M}\p{N}]+/gu) || []
        }
      }
    },
    _render(src, env, md) {
      // The command rows are rendered by Vue and otherwise absent from the Markdown index.
      const match = /^(?:(zh|ja|ko|ar)\/)?commands\.md$/.exec(env.relativePath)
      if (match) {
        const rows = JSON.parse(readFileSync(new URL(`./commands/${match[1] || 'en'}.json`, import.meta.url), 'utf8'))
        src += rows.map(row => `\n\n## ${row.name} {#${row.id}}\n\n${row.id} ${row.description} ${row.keywords}`).join('')
      }
      const html = md.render(src, env)
      return env.frontmatter?.search === false ? '' : html
    }
  }
}
