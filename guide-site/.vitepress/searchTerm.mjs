// VitePress also runs this function in the browser. Keep it self-contained.
export function searchTerm(text) {
  return text.normalize('NFC').toLowerCase()
    .replace(/[\u0640\u064b-\u0652\u0670]/g, '') // Arabic elongation and optional vowel marks
    .replace(/i\u0307|ı/g, 'i') // Turkish uppercase queries and ASCII command IDs
}
