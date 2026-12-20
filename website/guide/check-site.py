"""Check the links and media in the assembled Pages artifact."""

from html.parser import HTMLParser
from pathlib import Path
import json
import re
import sys
from urllib.parse import unquote, urljoin, urlsplit


class Page(HTMLParser):
    def __init__(self):
        super().__init__()
        self.links = []
        self.ids = set()
        self.language = None
        self.choices = {}
        self.language_menus = []
        self.menu_depth = 0
        self.description = ""
        self.heading = ""
        self.card_titles = {}
        self.in_heading = False
        self.in_cards = False
        self.card = None
        self.in_card_title = False

    def handle_starttag(self, tag, attrs):
        fields = dict(attrs)
        if tag == "html":
            self.language = fields.get("lang")
        if tag == "meta" and fields.get("name") == "description":
            self.description = fields.get("content", "").strip()
        if tag == "h1":
            self.in_heading = True
        if tag == "div" and fields.get("class") == "guide-next":
            self.in_cards = True
        if self.in_cards and tag == "a":
            self.card = fields.get("href")
        if self.card and tag == "strong":
            self.in_card_title = True
            self.card_titles[self.card] = ""
        if "data-language" in fields and fields["data-language"] != "auto":
            self.choices[fields["data-language"]] = fields
        if tag == "div":
            if "translations" in fields.get("class", "").split():
                self.language_menus.append([])
                self.menu_depth = 1
            elif self.menu_depth:
                self.menu_depth += 1
        if self.menu_depth and (tag == "a" or fields.get("aria-current") == "true"):
            self.language_menus[-1].append(fields.get("href"))
        if tag == "meta" and (fields.get("property") == "og:image" or fields.get("name") == "twitter:image"):
            self.links.append(fields["content"])
        for name, value in attrs:
            if name == "id":
                self.ids.add(value)
            if value and name in ("href", "src", "poster"):
                self.links.append(value)

    def handle_endtag(self, tag):
        if tag == "h1":
            self.in_heading = False
        elif tag == "div":
            self.in_cards = False
            if self.menu_depth:
                self.menu_depth -= 1
        elif tag == "a":
            self.card = None
        elif tag == "strong":
            self.in_card_title = False

    def handle_data(self, data):
        if self.in_heading:
            self.heading += data.replace("\u200b", "")  # VitePress permalink
        if self.in_card_title:
            self.card_titles[self.card] += data


class HomepageText(HTMLParser):
    """Collect source strings even if a label went missing from every dictionary."""

    def __init__(self):
        super().__init__()
        self.keys = set()
        self.in_body = False
        self.skip = None

    def handle_starttag(self, tag, attrs):
        fields = dict(attrs)
        if tag == "body":
            self.in_body = True
        if tag == "meta" and fields.get("name", fields.get("property")) in (
            "description", "og:description", "twitter:description", "og:image:alt", "twitter:image:alt"
        ):
            self.keys.add(fields["content"])
        if tag in ("script", "style") or fields.get("data-language", "auto") != "auto":
            self.skip = tag
        for attr in ("aria-label", "alt"):
            if fields.get(attr):
                self.keys.add(fields[attr])

    def handle_endtag(self, tag):
        if tag == self.skip:
            self.skip = None

    def handle_data(self, data):
        if self.in_body and not self.skip and any(c.isalpha() for c in data):
            self.keys.add(data.strip())


def check_languages(root, pages, errors):
    source = Path(__file__).resolve().parent
    articles = {p.with_suffix(".html").name for p in source.glob("*.md")}
    commands = json.loads((source / ".vitepress/commands/en.json").read_text(encoding="utf-8"))
    homepage = pages[root / "index.html"]
    registry = (source.parents[1] / "WtProgram/Shared/Localization.fs").read_text(encoding="utf-8")
    table = registry.split("let languages =", 1)[1].split("|]", 1)[0]
    app_languages = set(re.findall(r'"([\w-]+)"\s*,\s*"[^"]+"\s*,\s*"[^"]+"', table))
    if homepage.choices.keys() != app_languages:
        errors.add(f"Homepage and app languages differ: {sorted(homepage.choices.keys() ^ app_languages)}")
    dictionaries = {}
    for code, option in homepage.choices.items():
        if code != "en":
            dictionary = root / "assets/site/locales" / (code + ".json")
            if not dictionary.is_file():
                errors.add(f"{code}: missing homepage translation")
            else:
                dictionaries[code] = json.loads(dictionary.read_text(encoding="utf-8"))

        directory = root / "guide" if code == "en" else root / "guide" / code
        expected = directory.relative_to(root).as_posix() + "/"
        if option.get("data-guide", "guide/") != expected:
            errors.add(f"{code}: homepage guide destination should be {expected}")

        slug = "root" if code == "en" else code
        chunks = list((root / "guide/assets/chunks").glob(f"@localSearchIndex{slug}.*.js"))
        if len(chunks) != 1:
            errors.add(f"{code}: expected one local search index, found {len(chunks)}")
            continue
        index = chunks[0].read_text(encoding="utf-8")
        anchors = set(re.findall(r'"(/guide/[^"]*#[^"]+)"', index))
        urls = {anchor.partition("#")[0] for anchor in anchors}
        for name in articles:
            file = directory / name
            page = pages.get(file)
            if page is None or page.language != option["lang"]:
                errors.add(f"{expected}{name}: missing article or incorrect language")
            elif not page.description or page.description in ("A VitePress site", "WindowTabs user guide"):
                errors.add(f"{expected}{name}: missing article description")
            article = "" if name == "index.html" else name
            url = "/" + expected + article
            # Desktop and compact navigation both render the current language without a link.
            menu = [
                None if other == code else "/" + choice.get("data-guide", "guide/") + article
                for other, choice in homepage.choices.items()
            ]
            if page and page.language_menus != [menu, menu]:
                errors.add(f"{url}: check language order against the homepage and links to the same article")
            if url not in urls:
                errors.add(f"{code}: article missing from search: {url}")
        reference = pages.get(directory / "commands.html")
        rows = json.loads((source / f".vitepress/commands/{code}.json").read_text(encoding="utf-8"))
        if [(r["id"], r["category"]) for r in rows] != [(r["id"], r["category"]) for r in commands]:
            errors.add(f"{code}: command IDs or categories differ from the English reference")
        for row, original in zip(rows, commands):
            for field in ("name", "description", "keywords"):
                if (field == "name" or original[field].strip()) and not row[field].strip():
                    errors.add(f"{code}: missing {field} for command {row['id']}")
        for command in commands:
            identifier = command["id"]
            if not reference or identifier not in reference.ids or "/" + expected + "commands.html#" + identifier not in anchors:
                errors.add(f"{code}: command missing from reference or search: {identifier}")

    html = (root / "index.html").read_text(encoding="utf-8")
    embedded = re.search(r'<script type="application/json" id="site-locales">([^<]*)</script>', html)
    if not embedded or json.loads(embedded[1]) != dictionaries:
        errors.add("Homepage must embed all language dictionaries from assets/site/locales")
    if any(url.startswith("assets/site/preferences.js") for url in homepage.links):
        errors.add("Homepage must inline the language script before first display")

    markup = HomepageText()
    markup.feed(html)
    keys = markup.keys - {"WindowTabs", "GitHub"}
    keys.update(re.findall(r"translate\('([^']+)'\)", html))
    player = (root / "assets/site/player.js").read_text(encoding="utf-8")
    keys.update(re.findall(r"'([A-Za-z][^'\n]*\{n\}[^'\n]*)'", player))
    for entries in dictionaries.values():
        keys.update(entries)
    for code, entries in dictionaries.items():
        for key in keys:
            if not entries.get(key, "").strip():
                errors.add(f"{code}: missing translation for {key!r}")
            elif sorted(re.findall(r"\{\w+\}", entries[key])) != sorted(re.findall(r"\{\w+\}", key)):
                errors.add(f"{code}: incorrect placeholders for {key!r}")


def check(root):
    pages = {}
    errors = set()
    for path in root.rglob("*.html"):
        html = path.read_text(encoding="utf-8")
        page = Page()
        page.feed(html)
        pages[path] = page
        if root / "guide" in path.parents:
            source = path.relative_to(root).as_posix()
            markup = html.split("</main>", 1)[0]
            if "**" in markup:
                errors.add(f"{source}: unrendered Markdown emphasis")
            if page.language != "en":
                for label in ('aria-label="mobile navigation"', 'aria-label="extra navigation"',
                              'aria-label="toggle section"', 'aria-label="Permalink to ',
                              'title="Copy Code"', '>Skip to content<', ' Sidebar Navigation '):
                    if label in markup:
                        errors.add(f"{source}: untranslated control {label}")

    check_languages(root, pages, errors)
    for path, page in pages.items():
        source = path.relative_to(root).as_posix()
        for link in page.links:
            url = urlsplit(urljoin("https://windowtabs.app/" + source, link))
            if url.hostname != "windowtabs.app":
                continue
            target = root / unquote(url.path).lstrip("/")
            if target.is_dir():
                target = target / "index.html"
            if not target.is_file():
                errors.add(f"{source}: missing {link}")
            elif link in page.card_titles and target in pages and page.card_titles[link].strip() != pages[target].heading.strip():
                errors.add(f"{source}: outdated guide card title for {link}")
            elif target in pages and url.fragment and unquote(url.fragment) not in pages[target].ids:
                errors.add(f"{source}: missing anchor {link}")
    if errors:
        raise SystemExit("\n".join(sorted(errors)))
    print(f"Checked homepage translations, guide routes, search, links and media on {len(pages)} pages.")


if __name__ == "__main__":
    check(Path(sys.argv[1]).resolve())
