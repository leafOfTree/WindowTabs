from pathlib import Path
import tempfile
import unittest

from check_translations import check, check_locales


class TranslationCheckTests(unittest.TestCase):
    def test_empty_field(self):
        for value in ['("")', '(* pending *) ""', '((* nested (* comment *) *) (" "))']:
            with self.subTest(value=value):
                source = f'let close = {{ en="Close"; fr=\n{value} }}'
                self.assertEqual(check(source, ["fr"]), [(2, "close", "empty translation for fr")])

    def test_nonempty_field_and_commented_example(self):
        source = '(* Localization.literal "example" *)\nlet ok = { en="OK"; fr=("OK") }'
        self.assertEqual(check(source, ["fr"]), [])

    def _write_locales(self, root, files):
        for name, content in files.items():
            (Path(root) / name).write_text(content, encoding="utf-8")

    def test_check_locales_valid(self):
        source = 'let ok = loc "Common.ok"\n(* loc "Ignored.comment" *)\n// loc "Ignored.line"'
        with tempfile.TemporaryDirectory() as tmp:
            self._write_locales(tmp, {"en.tsv": "Common.ok\tOK\n", "zh.tsv": "Common.ok\t确定\n"})
            self.assertEqual(check_locales(source, tmp, ["en", "zh"]), [])

    def test_check_locales_missing_and_unexpected_files(self):
        source = 'let ok = loc "Common.ok"'
        with tempfile.TemporaryDirectory() as tmp:
            self._write_locales(tmp, {"en.tsv": "Common.ok\tOK\n", "extra.tsv": "Common.ok\tExtra\n"})
            findings = check_locales(source, tmp, ["en", "zh"])
            self.assertIn(("zh.tsv", 0, "missing locale file"), findings)
            self.assertIn(("extra.tsv", 0, "unexpected locale file"), findings)

    def test_check_locales_missing_extra_and_empty_keys(self):
        source = 'let ok = loc "Common.ok"\nlet cancel = loc "Common.cancel"'
        with tempfile.TemporaryDirectory() as tmp:
            self._write_locales(
                tmp,
                {
                    "en.tsv": "Common.ok\tOK\nCommon.cancel\tCancel\n",
                    "zh.tsv": "Common.ok\t\nCommon.extra\t多余\n",
                },
            )
            findings = check_locales(source, tmp, ["en", "zh"])
            self.assertIn(("zh.tsv", 2, "missing key 'Common.cancel'"), findings)
            self.assertIn(("zh.tsv", 2, "extra key 'Common.extra' not in en.tsv"), findings)
            self.assertIn(("zh.tsv", 1, "empty translation for 'Common.ok'"), findings)

    def test_check_locales_duplicate_and_unused_and_missing_ref(self):
        source = 'let ok = loc "Common.ok"\nlet missing = loc "Common.missing"'
        with tempfile.TemporaryDirectory() as tmp:
            self._write_locales(
                tmp,
                {
                    "en.tsv": "Common.ok\tOK\nCommon.ok\tOK2\nCommon.unused\tUnused\n",
                    "zh.tsv": "Common.ok\t确定\nCommon.unused\t未用\n",
                },
            )
            findings = check_locales(source, tmp, ["en", "zh"])
            self.assertIn(("en.tsv", 2, "duplicate key 'Common.ok'"), findings)
            self.assertIn(("Strings.fs", 2, "missing key 'Common.missing' in en.tsv"), findings)
            self.assertIn(("en.tsv", 3, "unused key 'Common.unused' not referenced in Strings.fs"), findings)


if __name__ == "__main__":
    unittest.main()
