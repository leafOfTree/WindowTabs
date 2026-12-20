import { mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

const root = new URL('../', import.meta.url)
const read = path => readFileSync(new URL(path, root), 'utf8')

export function homepage() {
  const html = read('index.html')
  const script = /<script src="assets\/site\/preferences\.js(?:\?[^"]*)?"><\/script>/
  if (!script.test(html)) throw new Error('Missing homepage preferences script')
  const folder = 'assets/site/locales/'
  const dictionaries = Object.fromEntries(readdirSync(new URL(folder, root))
    .filter(name => name.endsWith('.json'))
    .map(name => [name.slice(0, -5), JSON.parse(read(folder + name))]))
  const data = JSON.stringify(dictionaries).replaceAll('<', '\\u003c')
  const preferences = read('assets/site/preferences.js')

  // Hide streamed English markup only when scripting is enabled. Reveal in a
  // separate script so even a failure in preferences leaves the page readable.
  return html.replace('</head>', '<script>document.documentElement.style.visibility="hidden"</script></head>')
    .replace(script, () => `<script type="application/json" id="site-locales">${data}</script>
<script>${preferences}</script>
<script>document.documentElement.style.visibility=""</script>`)
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const output = new URL('../_site/', root)
  mkdirSync(output, { recursive: true })
  writeFileSync(new URL('index.html', output), homepage())
}
