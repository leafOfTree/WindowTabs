import { readFileSync } from 'node:fs'
import { searchTerm } from './searchTerm.mjs'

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
      zh: translations('搜索指南', '显示详细内容', '清空搜索', '返回', '没有找到相关内容', '选择', '切换结果', '关闭', '向上键', '向下键'),
      'zh-Hant': translations('搜尋指南', '顯示詳細內容', '清除搜尋', '返回', '找不到相符的內容', '選取', '切換結果', '關閉', '向上鍵', '向下鍵'),
      th: translations('ค้นหาในคู่มือ', 'แสดงรายละเอียด', 'ล้างการค้นหา', 'ย้อนกลับ', 'ไม่พบผลลัพธ์', 'เลือก', 'เลื่อน', 'ปิด', 'ลูกศรขึ้น', 'ลูกศรลง'),
      hi: translations('दस्तावेज़ों में खोजें', 'विवरण दिखाएँ', 'खोज साफ़ करें', 'वापस जाएँ', 'कोई परिणाम नहीं मिला', 'चुनें', 'आगे-पीछे जाएँ', 'बंद करें', 'ऊपर का तीर', 'नीचे का तीर'),
      uk: translations('Пошук у документації', 'Показати подробиці', 'Очистити пошук', 'Назад', 'Нічого не знайдено', 'вибрати', 'перейти', 'закрити', 'Стрілка вгору', 'Стрілка вниз'),
      ru: translations('Поиск по документации', 'Показать подробности', 'Очистить поиск', 'Назад', 'Ничего не найдено', 'выбрать', 'перейти', 'закрыть', 'Стрелка вверх', 'Стрелка вниз'),
      vi: translations('Tìm trong tài liệu', 'Hiện chi tiết', 'Xóa tìm kiếm', 'Quay lại', 'Không tìm thấy kết quả', 'chọn', 'di chuyển', 'đóng', 'Mũi tên lên', 'Mũi tên xuống'),
      tr: translations('Belgelerde ara', 'Ayrıntıları göster', 'Aramayı temizle', 'Geri', 'Sonuç bulunamadı', 'seç', 'sonuçlarda gezin', 'kapat', 'Yukarı ok', 'Aşağı ok'),
      id: translations('Cari di panduan', 'Tampilkan detail', 'Hapus pencarian', 'Kembali', 'Tidak ada hasil', 'pilih', 'telusuri', 'tutup', 'Panah atas', 'Panah bawah'),
      pl: translations('Szukaj w dokumentacji', 'Pokaż szczegóły', 'Wyczyść wyszukiwanie', 'Wstecz', 'Brak wyników', 'wybierz', 'przejdź', 'zamknij', 'Strzałka w górę', 'Strzałka w dół'),
      nl: translations('Zoeken in de documentatie', 'Details tonen', 'Zoekveld wissen', 'Terug', 'Geen resultaten gevonden', 'selecteren', 'navigeren', 'sluiten', 'Pijl omhoog', 'Pijl omlaag'),
      it: translations('Cerca nella documentazione', 'Mostra dettagli', 'Cancella ricerca', 'Indietro', 'Nessun risultato', 'seleziona', 'naviga', 'chiudi', 'Freccia su', 'Freccia giù'),
      'pt-BR': translations('Buscar na documentação', 'Mostrar detalhes', 'Limpar busca', 'Voltar', 'Nenhum resultado encontrado', 'selecionar', 'navegar', 'fechar', 'Seta para cima', 'Seta para baixo'),
      de: translations('Dokumentation durchsuchen', 'Details anzeigen', 'Suche leeren', 'Zurück', 'Keine Ergebnisse gefunden', 'Auswählen', 'Navigieren', 'Schließen', 'Pfeil nach oben', 'Pfeil nach unten'),
      fr: translations('Rechercher dans la documentation', 'Afficher les détails', 'Effacer la recherche', 'Retour', 'Aucun résultat', 'sélectionner', 'parcourir', 'fermer', 'Flèche haut', 'Flèche bas'),
      es: translations('Buscar en la documentación', 'Mostrar detalles', 'Borrar búsqueda', 'Volver', 'No se encontraron resultados', 'seleccionar', 'navegar', 'cerrar', 'Flecha arriba', 'Flecha abajo'),
      ja: translations('ガイドを検索', '詳細を表示', '検索をクリア', '戻る', '検索結果がありません', '選択', '移動', '閉じる', '上矢印', '下矢印'),
      ko: translations('가이드 검색', '자세히 보기', '검색어 지우기', '뒤로', '검색 결과가 없습니다', '선택', '이동', '닫기', '위쪽 화살표', '아래쪽 화살표'),
      ar: translations('بحث في الدليل', 'عرض التفاصيل', 'مسح البحث', 'رجوع', 'لا توجد نتائج', 'اختيار', 'تنقّل', 'إغلاق', 'السهم لأعلى', 'السهم لأسفل')
    },
    miniSearch: {
      options: {
        processTerm: searchTerm,
        // VitePress serializes this function so indexing and browser queries use the same boundaries.
        tokenize(text) {
          const thai = /\p{Script=Thai}/u.test(text)
          if (typeof Intl.Segmenter === 'function' && (thai || /[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}]/u.test(text))) {
            const segmenter = new Intl.Segmenter(thai ? 'th' : 'ja', { granularity: 'word' })
            return Array.from(segmenter.segment(text)).filter(word => word.isWordLike).map(word => word.segment)
          }
          return text.match(/[\p{L}\p{M}\p{N}]+/gu) || []
        }
      }
    },
    _render(src, env, md) {
      // The command rows are rendered by Vue and otherwise absent from the Markdown index.
      const match = /^(?:(zh|zh-Hant|ja|ko|ar|es|fr|de|pt-BR|it|nl|pl|id|tr|vi|ru|uk|hi|th)\/)?commands\.md$/.exec(env.relativePath)
      if (match) {
        const rows = JSON.parse(readFileSync(new URL(`./commands/${match[1] || 'en'}.json`, import.meta.url), 'utf8'))
        src += rows.map(row => `\n\n## ${row.name} {#${row.id}}\n\n${row.id} ${row.description} ${row.keywords}`).join('')
      }
      const html = md.render(src, env)
      return env.frontmatter?.search === false ? '' : html
    }
  }
}
