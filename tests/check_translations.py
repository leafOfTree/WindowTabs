"""Check the F# string catalog and locale TSV tables for unfinished release translations."""

from pathlib import Path
import re
import sys


SHARED = Path(__file__).resolve().parents[1] / "WtProgram" / "Shared"
CATALOG = SHARED / "Strings.fs"
LOCALE_DIR = Path(__file__).resolve().parents[1] / "WtProgram" / "Resources" / "Locale"
TOKENS = re.compile(
    r'\(\*|//[^\n]*|"(?:\\.|[^"\\])*"|\bLocalization\s*\.\s*literal\b'
    r'|\blet\s+(?:private\s+)?(\w+)|\b(\w+)\s*=(?!=)|[{}]|[^\s]',
    re.DOTALL,
)
COMMENT_DELIMITERS = re.compile(r'\(\*|\*\)')
KEY_CALL = re.compile(r'\b(?:loc|LocalizedText\s*\.\s*key)\s*\(?\s*"([^"\\]*)"')


def _strip_comments(source):
    """Replace comments with spaces while keeping line numbers intact."""
    out = []
    pos = 0
    pattern = re.compile(r'\(\*|//[^\n]*|"(?:\\.|[^"\\])*"', re.DOTALL)
    while match := pattern.search(source, pos):
        out.append(source[pos:match.start()])
        token = match[0]
        end = match.end()
        if token == "(*":
            depth = 1
            for delimiter in COMMENT_DELIMITERS.finditer(source, end):
                depth += 1 if delimiter[0] == "(*" else -1
                if not depth:
                    end = delimiter.end()
                    break
            else:
                end = len(source)
            comment = source[match.start():end]
            out.append("".join("\n" if ch == "\n" else " " for ch in comment))
        elif token.startswith("//"):
            out.append(" " * len(token))
        else:
            out.append(token)
        pos = end
    out.append(source[pos:])
    return "".join(out)


def check(source, languages):
    findings = []
    records = []
    entry = ""
    field = None
    line = 1
    end = 0
    while match := TOKENS.search(source, end):
        line += source.count("\n", end, match.start())
        token = match[0]
        end = match.end()
        if token == "(*":
            depth = 1
            for delimiter in COMMENT_DELIMITERS.finditer(source, end):
                depth += 1 if delimiter[0] == "(*" else -1
                if not depth:
                    end = delimiter.end()
                    break
            else:
                end = len(source)
            token = source[match.start():end]
        if token.startswith(("//", "(*")):
            if "TODO(l10n)" in token:
                findings.append((line, entry, "pending translation review"))
        elif token == "(" and field:
            pass  # Grouping parentheses do not supply the field value.
        elif token.startswith("Localization"):
            findings.append((line, entry, "English fallback for " + ", ".join(languages)))
        elif match[1]:
            entry = match[1]
        elif match[2]:
            field = match[2]
        elif token == "{":
            records.append({})
            field = None
        elif token == "}" and records:
            values = records.pop()
            if "en" in values:
                en_blank, en_location = values["en"]
                if not en_blank:
                    for name, (blank, location) in values.items():
                        if blank and name in languages:
                            findings.append((location, entry, "empty translation for " + name))
                else:
                    for name, (blank, location) in values.items():
                        if not blank and name in languages:
                            findings.append((en_location, entry, "empty English text with translation for " + name))
            field = None
        else:
            if records and field:
                records[-1][field] = (bool(re.fullmatch(r'"\s*"', token)), line)
            field = None
        line += token.count("\n")
    return findings


def _parse_tsv(path):
    entries = {}
    errors = []
    text = path.read_text(encoding="utf-8")
    for lineno, raw in enumerate(text.splitlines(), 1):
        if not raw:
            continue
        if "TODO(l10n)" in raw:
            errors.append((path.name, lineno, "pending translation review"))
        if "\t" not in raw:
            errors.append((path.name, lineno, "missing tab separator"))
            continue
        key, value = raw.split("\t", 1)
        if not key:
            errors.append((path.name, lineno, "empty key"))
            continue
        if key in entries:
            errors.append((path.name, lineno, f"duplicate key '{key}'"))
            continue
        entries[key] = (value, lineno)
    return entries, errors


def check_locales(source, locale_dir, language_codes):
    findings = []
    locale_path = Path(locale_dir)
    if not locale_path.is_dir():
        return [(str(locale_path), 0, "missing locale directory")]

    expected_files = {f"{code}.tsv" for code in language_codes}
    actual_files = {p.name for p in locale_path.glob("*.tsv")}
    for name in sorted(expected_files - actual_files):
        findings.append((name, 0, "missing locale file"))
    for name in sorted(actual_files - expected_files):
        findings.append((name, 0, "unexpected locale file"))

    tables = {}
    for code in language_codes:
        tsv = locale_path / f"{code}.tsv"
        if tsv.is_file():
            entries, errors = _parse_tsv(tsv)
            tables[code] = entries
            findings.extend(errors)

    if "en" in tables:
        en_table = tables["en"]
        en_keys = set(en_table)
        for code in language_codes:
            if code == "en" or code not in tables:
                continue
            table = tables[code]
            name = f"{code}.tsv"
            for key in sorted(en_keys - set(table)):
                findings.append((name, en_table[key][1], f"missing key '{key}'"))
            for key in sorted(set(table) - en_keys):
                findings.append((name, table[key][1], f"extra key '{key}' not in en.tsv"))
            for key in sorted(en_keys & set(table)):
                en_blank = not en_table[key][0].strip()
                tr_val, tr_line = table[key]
                tr_blank = not tr_val.strip()
                if not en_blank and tr_blank:
                    findings.append((name, tr_line, f"empty translation for '{key}'"))
                elif en_blank and not tr_blank:
                    findings.append(("en.tsv", en_table[key][1], f"empty English text with translation for '{key}' in {code}"))

        stripped = _strip_comments(source)
        referenced = {}
        for lineno, line_text in enumerate(stripped.splitlines(), 1):
            for match in KEY_CALL.finditer(line_text):
                referenced.setdefault(match[1], lineno)
        for key, lineno in referenced.items():
            if key not in en_table:
                findings.append(("Strings.fs", lineno, f"missing key '{key}' in en.tsv"))
        for key in sorted(en_keys - set(referenced)):
            findings.append(("en.tsv", en_table[key][1], f"unused key '{key}' not referenced in Strings.fs"))

    return findings


if __name__ == "__main__":
    definition = (SHARED / "Localization.fs").read_text(encoding="utf-8-sig")
    record = definition.split("type LocalizedRecord =", 1)[1].split("}", 1)[0]
    languages = [name for name in re.findall(r'\b(\w+)\s*:\s*string\b', record) if name != "en"]
    if not languages:
        sys.exit("Could not read the LocalizedRecord language fields.")
    lang_table = definition.split("let languages =", 1)[1].split("|]", 1)[0]
    language_codes = re.findall(r'"([\w-]+)"\s*,\s*"[^"]+"\s*,\s*"[^"]+"', lang_table)
    if not language_codes:
        sys.exit("Could not read Localization.languages.")

    source = CATALOG.read_text(encoding="utf-8-sig")
    findings = check(source, languages)
    locale_findings = check_locales(source, LOCALE_DIR, language_codes)

    for line, entry, message in findings:
        print(f"WtProgram/Shared/Strings.fs:{line}: {entry}: {message}")
    for filename, line, message in locale_findings:
        prefix = LOCALE_DIR / filename if filename.endswith(".tsv") else filename
        print(f"{prefix}:{line}: {message}")
    if findings or locale_findings:
        sys.exit("Finish the listed translations before releasing.")
    print("No pending translation markers, English fallback entries or empty translations found.")
