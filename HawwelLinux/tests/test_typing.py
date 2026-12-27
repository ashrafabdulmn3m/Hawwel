"""متابعة الكتابة: الكلمة الغلط تتصلّح، والصح ما يتلمسش، والمسح عمره ما يمسح حاجة غلط."""

import random
import unittest

from harness import CONVERTER, ROOT, TypedField, dictionary, wrong

from hawwel.typing_tracker import TypingTracker


def typed(keys, **kw):
    return TypedField(**kw).type(keys).text


class TypingTests(unittest.TestCase):
    def test_wrong_words_are_fixed(self):
        self.assertEqual(typed("lvpfh "), "مرحبا ")
        self.assertEqual(typed("اثممخ "), "hello ")
        self.assertEqual(typed("اثممخ\n"), "hello\n")
        self.assertEqual(typed("هى فاث "), "in the ")  # الكلمة التانية وضّحت إن الأولى غلط
        self.assertEqual(typed(wrong("right now") + " "), "right now ")

    def test_correct_sentences_stay(self):
        for sentence in ("hello my friend how are you today ", "انا رايح الشغل دلوقتي وهكلمك بعدين ",
                         "ابعتلي الملف على email بتاعي ", "the meeting is at 5 in Cairo ", "id is in the tag ",
                         "هي في البيت عن قريب "):
            with self.subTest(sentence):
                self.assertEqual(typed(sentence), sentence)

    def test_common_words(self):
        """كل الكلمات الشائعة: الصح ما يتلمسش أبداً، والغلط يتصلّح في الغالب الأعم (من غير أي قاموس)"""
        for lang in ("ar", "en"):
            words = (ROOT / f"hawwel/data/words-{lang}.txt").read_text(encoding="utf-8").split()
            self.assertGreater(len(words), 1000)
            self.assertEqual([w for w in words if typed(w + " ") != w + " "], [])
            ok = sum(typed(wrong(w) + " ") == w + " " for w in words) / len(words)
            self.assertGreater(ok, 0.97, lang)

    def test_dictionary(self):
        spell = dictionary("farm", "leg", "zebra")
        self.assertEqual(typed("farm ", spell=spell), "farm ")
        self.assertEqual(typed("leg ", spell=spell), "leg ")
        self.assertEqual(typed(CONVERTER.to_arabic("zebra") + " ", spell=spell), "zebra ")


class EditingTests(unittest.TestCase):
    def test_backspace_only_deletes(self):
        self.assertEqual(typed("lvpfh ⌫⌫"), "مرحب")
        self.assertEqual(typed("lvpfh ⌫ "), "مرحبا ")
        self.assertEqual(typed("lvpfh ⌫⌫تين "), "مرحبتين ")
        self.assertEqual(typed("اثمممم⌫⌫خ "), "hello ")
        self.assertEqual(typed("لاخ⌫خخن "), "book ")

    def test_retyped_word_is_kept(self):
        f = TypedField().type("lvpfh ⌫⌫⌫⌫⌫⌫lvpfh ")
        self.assertEqual(f.text, "lvpfh ")
        self.assertIn("lvpfh", f.tracker.ignored)
        self.assertEqual(f.type("lvpfh ").text, "lvpfh lvpfh ")

    def test_part_of_a_word_is_not_touched(self):
        self.assertEqual(typed("←lvpfh ", text="abc"), "abclvpfh ")
        self.assertEqual(typed("←lvpfh ", text="abc", readable=False), "abclvpfh ")
        self.assertEqual(typed("🖱lvpfh ", readable=False), "مرحبا ")

    def test_random_editing_never_deletes_other_text(self):
        rnd = random.Random(7)
        words = ["lvpfh", "اثممخ", "hello", "مرحبا", "hgfdj", "فاث", "هى", "لاخخن", "a;vhW", "قهلاف", "book", "كتاب", ";dt",
                 "،", "123"]
        changes = 0
        for _ in range(2000):
            f = TypedField(readable=rnd.random() < 0.5, keyboard_stays=rnd.random() < 0.7)
            for _ in range(12):
                f.type(rnd.choice(words))
                if rnd.random() < 0.33:
                    f.type("⌫" * rnd.randint(1, 6))
                if rnd.random() < 0.08:
                    f.type("←")
                f.type("\n" if rnd.random() < 0.1 else " ")
                if rnd.random() < 0.25:
                    f.type("⌫" * rnd.randint(1, 4))
                self.assertIsNone(f.wrong_delete)
            changes += len(f.changes)
        self.assertGreater(changes, 2000)  # الاختبار فعلاً فيه تحويلات


class UndoTests(unittest.TestCase):
    def test_shortcut_right_after_teaches(self):
        f = TypedField().type("lvpfh ").press_shortcut()
        self.assertEqual(f.text, "lvpfh ")
        self.assertIn("lvpfh", f.tracker.ignored)
        self.assertEqual(f.type("lvpfh ").text, "lvpfh lvpfh ")
        self.assertEqual(typed("lvpfh ", ignored=f.tracker.ignored), "lvpfh ")

    def test_later_or_other_text_does_not(self):
        late = TypedField().type("lvpfh ")
        late.now += 40
        late.press_shortcut()
        self.assertEqual(late.tracker.ignored, [])
        self.assertFalse(TypedField().type("lvpfh ").tracker.manual_flip("كلام تاني"))

    def test_list_is_limited(self):
        many = TypingTracker(f"w{i}" for i in range(900))
        self.assertEqual(len(many.ignored), 500)
        self.assertEqual(many.ignored[-1], "w899")


if __name__ == "__main__":
    unittest.main()
