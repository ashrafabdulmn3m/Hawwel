"""آخر كلمة قبل المؤشر، وتحديدها بالأسهم."""

import random
import unittest

from harness import KeyBox

from hawwel.last_word import Found, split, word_length


class LastWordTests(unittest.TestCase):
    def test_word_length(self):
        for text, n in {"hello world": 5, "hello world ": 6, "انا ;dt ": 4, "so ًاشف": 4, "hello\n": 0, "": 0, "   ": 0,
                        "\ufffcabc": 3}.items():
            with self.subTest(text):
                self.assertEqual(word_length(text), n)

    def test_split(self):
        self.assertEqual(split("lvpfh"), ("", "lvpfh"))
        self.assertEqual(split("some lvpfh "), ("some ", "lvpfh "))
        self.assertEqual(split("a\n"), ("a\n", ""))


class KeysTests(unittest.TestCase):
    def test_simple_cases(self):
        for gtk in (False, True):
            for rtl in (False, True):
                with self.subTest(gtk=gtk, rtl=rtl):
                    self.assertEqual(KeyBox("some lvpfh ", rtl, gtk=gtk).find().word, "lvpfh ")
                    self.assertEqual(KeyBox("one two three", rtl, caret=7, gtk=gtk).find().word, "two")
                    self.assertEqual(KeyBox("lvpfh", rtl, gtk=gtk).find().word, "lvpfh")
                    self.assertIsNone(KeyBox("", rtl, gtk=gtk).find())
        box = KeyBox("انا عايز ;dt", True)
        self.assertEqual(box.find(), Found("", ";dt", True))
        self.assertEqual(box.selected, ";dt")

    def test_random_text_and_caret(self):
        """يا إما الكلمة الصح بالظبط، يا إما ولا حاجة والمؤشر مكانه"""
        rnd = random.Random(7)
        bits = ["hello", "lvpfh", ";dt", "انا", "كلام", "l[jl]", "a", " ", " ", " ", "  ", "\n", "it's", "(ok)"]
        for gtk in (False, True):
            missed_at_end = checked = 0
            for _ in range(8000):
                text = "".join(rnd.choice(bits) for _ in range(rnd.randint(2, 8)))
                caret = rnd.randint(1, len(text)) if rnd.random() < 0.33 else len(text)
                box = KeyBox(text, rnd.random() < 0.5, caret, gtk)
                expected = split(text[:caret])[1]
                if not expected or (gtk and text[caret:].startswith(expected)):
                    continue  # المؤشر في نص كلمة نصّينها زي بعض ("هاها"): الأسهم في GNOME ما بتفرّقش بينهم
                checked += 1
                found = box.find()
                where = f"gtk={gtk} rtl={box.rtl} {text!r} caret={caret} → {found}"
                if found is None:
                    self.assertEqual((box.caret, box.selected), (caret, ""), where)
                    missed_at_end += caret == len(text) and len(expected) < 10
                else:
                    self.assertEqual(found.word, expected, where)
                    self.assertEqual(box.selected, found.before + expected, where)
                    self.assertTrue(text[:caret].endswith(box.selected), where)
                    # التراجع بيرجّع المؤشر مكانه
                    box.collapse(found.collapse_left)
                    self.assertEqual(box.caret, caret, where)
            self.assertGreater(checked, 4000)
            self.assertEqual(missed_at_end, 0, f"gtk={gtk}")


if __name__ == "__main__":
    unittest.main()
