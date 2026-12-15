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

    def handle_starttag(self, tag, attrs):
        fields = dict(attrs)
        if tag == "html":
            self.language = fields.get("lang")
        if "data-language" in fields and fields["data-language"] != "auto":
            self.choices[fields["data-language"]] = fields
        if tag == "meta" and (fields.get("property") == "og:image" or fields.get("name") == "twitter:image"):
            self.links.append(fields["content"])
        for name, value in attrs:
            if name == "id":
                self.ids.add(value)
            if value and name in ("href", "src", "poster"):
                self.links.append(value)


def check_languages(root, pages, errors):
    source = Path(__file__).resolve().parent
    articles = {p.with_suffix(".html").name for p in source.glob("*.md")}
    commands = json.loads((source / ".vitepress/commands/en.json").read_text(encoding="utf-8"))
    homepage = pages[root / "index.html"]
    registry = (source.parent / "WtProgram/Shared/Localization.fs").read_text(encoding="utf-8")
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
            page = pages.get(directory / name)
            if page is None or page.language != option["lang"]:
                errors.add(f"{expected}{name}: missing article or incorrect language")
            url = "/" + expected + ("" if name == "index.html" else name)
            if url not in urls:
                errors.add(f"{code}: article missing from search: {url}")
        reference = pages.get(directory / "commands.html")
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

    keys = set().union(*(entries.keys() for entries in dictionaries.values()))
    for code, entries in dictionaries.items():
        for key in keys:
            if not entries.get(key, "").strip():
                errors.add(f"{code}: missing translation for {key!r}")


def check(root):
    pages = {}
    for path in root.rglob("*.html"):
        page = Page()
        page.feed(path.read_text(encoding="utf-8"))
        pages[path] = page

    errors = set()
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
            elif target in pages and url.fragment and unquote(url.fragment) not in pages[target].ids:
                errors.add(f"{source}: missing anchor {link}")
    if errors:
        raise SystemExit("\n".join(sorted(errors)))
    print(f"Checked homepage translations, guide routes, search, links and media on {len(pages)} pages.")


if __name__ == "__main__":
    check(Path(sys.argv[1]).resolve())
