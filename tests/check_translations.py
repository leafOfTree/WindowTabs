"""Check the F# string catalog for unfinished release translations."""

from pathlib import Path
import re
import sys


SHARED = Path(__file__).resolve().parents[1] / "WtProgram" / "Shared"
CATALOG = SHARED / "Strings.fs"
TOKENS = re.compile(
    r'\(\*|//[^\n]*|"(?:\\.|[^"\\])*"|\bLocalization\s*\.\s*literal\b'
    r'|\blet\s+(?:private\s+)?(\w+)|\b(\w+)\s*=(?!=)|[{}]|[^\s]',
    re.DOTALL,
)
COMMENT_DELIMITERS = re.compile(r'\(\*|\*\)')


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


if __name__ == "__main__":
    definition = (SHARED / "Localization.fs").read_text(encoding="utf-8-sig")
    record = definition.split("type LocalizedText =", 1)[1].split("}", 1)[0]
    languages = [name for name in re.findall(r'\b(\w+)\s*:\s*string\b', record) if name != "en"]
    if not languages:
        sys.exit("Could not read the LocalizedText language fields.")
    findings = check(CATALOG.read_text(encoding="utf-8-sig"), languages)
    for line, entry, message in findings:
        print(f"WtProgram/Shared/Strings.fs:{line}: {entry}: {message}")
    if findings:
        sys.exit("Finish the listed translations before releasing.")
    print("No pending translation markers, English fallback entries or empty translations found.")
