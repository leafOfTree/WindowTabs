"""Package the project's Unicode 17 emoji list with CLDR names and search words.

Run manually with Python 3.10+ and zopfli==0.4.3 after changing EmojiCatalog.txt or EmojiLabels.tsv.
Supply the directory containing the unmodified Unicode CLDR JSON archives from
https://registry.npmjs.org/cldr-annotations-full/-/cldr-annotations-full-49.0.0.tgz
https://registry.npmjs.org/cldr-annotations-derived-full/-/cldr-annotations-derived-full-49.0.0.tgz

Neither building WindowTabs nor using the picker needs Python or a network connection.
Each catalog row has a category, emoji, Chinese|English names and optional
space-separated search terms. Keep the Unicode notice after the blank line.
"""

import argparse
import base64
import hashlib
import io
import json
from pathlib import Path
import re
import tarfile
import zipfile

from compress_zip import recompress


APP = Path(__file__).resolve().parents[1] / "WtProgram"
RESOURCES = APP / "Resources"
ARCHIVES = {
    "cldr-annotations-full-49.0.0.tgz":
        "AYFll+64o58nWlCq+EEmQE1G+zyw6avVdYlsr4edLEQ3tTb7tVldu2ICD4bbCyx62cchP4j5lUtXLbFqajqgbg==",
    "cldr-annotations-derived-full-49.0.0.tgz":
        "dao837mPbiEytwUeJSEBs6lE/83mWf6v5fE/9SUMLDttkHMr0M8TPjsixkTeKSHA0u5nDGeoHOBoGzlEHAG7Aw==",
}


def symbol(emoji):
    # CLDR omits the emoji presentation selector on some sequences.
    return emoji.replace("\ufe0f", "")


def extra_keywords(names, search):
    # EmojiCatalog.find tests each word as a substring of either field.
    # Keep the first occurrence so search order and the archive stay stable.
    return " ".join(dict.fromkeys(word for word in search.split(" ") if word and word not in names))


def read_cldr(directory, languages):
    locales = {"pt" if code == "pt-BR" else code: code for code in languages}
    data = {code: {} for code in languages}
    notices = set()
    for archive, digest in ARCHIVES.items():
        raw = (directory / archive).read_bytes()
        if hashlib.sha512(raw).digest() != base64.b64decode(digest):
            raise ValueError(f"Unexpected hash for {archive}")
        with tarfile.open(fileobj=io.BytesIO(raw), mode="r:gz") as package:
            for member in package:
                if member.name == "package/LICENSE":
                    notices.add(package.extractfile(member).read())
                if not member.name.endswith("/annotations.json"):
                    continue
                _, section, locale, _ = member.name.split("/")
                if locale in locales:
                    rows = json.load(package.extractfile(member))[section]["annotations"]
                    data[locales[locale]].update((symbol(k), v) for k, v in rows.items())
    if len(notices) != 1:
        raise ValueError("Check the Unicode licence in both archives")
    return data, notices.pop()


def build(directory):
    source = (APP / "Shared/Localization.fs").read_text(encoding="utf-8-sig")
    table = source.split("let languages =", 1)[1].split("|]", 1)[0]
    languages = re.findall(r'"([\w-]+)"\s*,\s*"[^"]+"\s*,\s*"[^"]+"', table)
    annotations, notice = read_cldr(directory, languages)
    # Short display labels for missing keycaps and names that list several synonyms.
    # The original CLDR terms remain searchable.
    labels = {}
    for line in (RESOURCES / "EmojiLabels.tsv").read_text(encoding="utf-8").splitlines():
        code, emoji, name = line.split("\t")
        if (code, emoji) in labels:
            raise ValueError(f"Duplicate label for {code} {emoji}")
        labels[code, emoji] = name

    catalog = (RESOURCES / "EmojiCatalog.txt").read_text(encoding="utf-8")
    rows = catalog.split("\n\n", 1)[0].splitlines()
    base = []
    extra = {code: [] for code in languages if code not in ("en", "zh")}
    for line in rows:
        _, emoji, fields = line.split("\t", 2)
        names, _, search = fields.partition("\t")
        search = extra_keywords(names, search)
        key = symbol(emoji)
        # Restore proper names such as country names to their original capitalization.
        original = "|".join(annotations[code][key]["tts"][0] for code in ("zh", "en"))
        if original.lower() != names:
            raise ValueError(f"Review the base labels for {emoji}")
        base.append(f"{emoji}\t{original}\t{search}")
        for code, output in extra.items():
            row = annotations[code].get(key, {})
            title = row.get("tts", [""])[0]
            display = labels.pop((code, emoji), title)
            if not display.strip() or any(c in display for c in "\t\r\n|"):
                raise ValueError(f"Missing or invalid display label for {code} {emoji}")
            words = " ".join([title, *row.get("default", [])]).lower().split()
            known = " ".join((display.lower(), names, search))
            keywords = " ".join(dict.fromkeys(w for w in words if w not in known))
            output.append(display + "\t" + keywords)
    if labels:
        raise ValueError(f"Labels outside the catalog: {list(labels)}")

    # All tables share the same order and ship together. A picker reads the base
    # table and at most one more table. Keep entry names, order and dates stable.
    output = io.BytesIO()
    with zipfile.ZipFile(output, "w") as archive:
        def write(name, content):
            info = zipfile.ZipInfo(name)
            info.create_system = 0
            archive.writestr(info, content, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)

        write("LICENSE.txt", notice)
        write("catalog.tsv", "\n".join(base) + "\n")
        for code, lines in extra.items():
            write(code + ".tsv", "\n".join(lines) + "\n")
    return recompress(output.getvalue())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    (RESOURCES / "EmojiAnnotations.zip").write_bytes(build(args.directory))
