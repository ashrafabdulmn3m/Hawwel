"""python3 -m unittest discover tests"""

import unittest

from harness import CONVERTER, dictionary, wrong

from hawwel.converter import convert, is_to_arabic
from hawwel.mixed_fix import fix


def fixed(text, spell=None):
    result = fix(text, CONVERTER, False, spell)
    return result.text if hasattr(result, "text") else result and result[0]


class ConverterTests(unittest.TestCase):
    def check(self, expected, text, **kw):
        with self.subTest(text):
            self.assertEqual(CONVERTER.convert(text, **kw), expected)

    def test_english_to_arabic(self):
        self.assertEqual(convert("lvpfh"), "مرحبا")
        self.assertEqual(convert("hgsghl ugd;l"), "السلام عليكم")
        self.assertEqual(convert("bl"), "لام")
        self.assertEqual(convert("a;vhW"), "شكراً")

    def test_arabic_to_english(self):
        self.check("lvpfh", "مرحبا")
        self.check("hello world", "اثممخ صخقمي")
        self.check("Hpl]", "أحمد")
        self.check("b", "لا")

    def test_b_and_gh(self):
        self.check("right", "قهلاف")
        self.check("night", "ىهلاف")
        self.check("right", "قهﻻف")  # كيبورد لينكس العربي بيكتب "لا" حرف واحد
        self.check("about the right book", wrong("about the right book"))

    def test_capitals(self):
        self.check("Hello World", wrong("Hello World"))
        self.check("What", "ًاشف")
        self.check("مرحبا", "LVPFH")
        self.check("مرحبا", "LVPFH", caps_lock=True)

    def test_marks_and_spaces(self):
        self.check("hello", "اثممخ\u200f")
        self.check("a\n b", "ش\n لا")

    def test_direction(self):
        self.assertTrue(is_to_arabic("hello"))
        self.assertTrue(is_to_arabic("lvpfh ya"))
        self.assertFalse(is_to_arabic("مرحبا"))
        self.assertFalse(is_to_arabic("مرحبا a"))


class MixedFixTests(unittest.TestCase):
    def test_wrong_words_are_fixed(self):
        for text, expected in {
            "انا اسمي شساقشب ةخاشةثي وشغال لقشحاهؤ يثسهلىثق": "انا اسمي ashraf mohamed وشغال graphic designer",
            "هبعتلك بهمث دلوقتي": "هبعتلك file دلوقتي",
            "this is hglav,u": "this is المشروع",
            "حمثشسث سثىي فاث lgt": "please send the ملف",
            "هى فاث ةخقىهىل": "in the morning",
        }.items():
            with self.subTest(text):
                self.assertEqual(fixed(text), expected)

    def test_correct_text_stays(self):
        for text in ("انا رايح الشغل بكرة ان شاء الله", "please send me the final version today",
                     "ابعتلي الـ file على الـ email", "https://example.com/a?b=c", "me@example.com", "في 2026 عندنا 3 مشاريع",
                     "my iPhone and GitHub", "CEO و HR", "", "   ", "123", "😀 👍"):
            with self.subTest(text):
                self.assertIsNone(fixed(text))

    def test_dictionary_helps(self):
        self.assertIsNone(fixed("farm", dictionary("farm")))


if __name__ == "__main__":
    unittest.main()
