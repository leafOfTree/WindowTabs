import unittest

from check_translations import check


class TranslationCheckTests(unittest.TestCase):
    def test_empty_field(self):
        for value in ['("")', '(* pending *) ""', '((* nested (* comment *) *) (" "))']:
            with self.subTest(value=value):
                source = f'let close = {{ en="Close"; fr=\n{value} }}'
                self.assertEqual(check(source, ["fr"]), [(2, "close", "empty translation for fr")])

    def test_nonempty_field_and_commented_example(self):
        source = '(* Localization.literal "example" *)\nlet ok = { en="OK"; fr=("OK") }'
        self.assertEqual(check(source, ["fr"]), [])


if __name__ == "__main__":
    unittest.main()
