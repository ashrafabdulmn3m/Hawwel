"""التحويل التلقائي في برنامج وهمي: الكلمة تتصلّح في مكانها، والمستخدم بيكتب بسرعة من غير ما حرف يضيع."""

import random
import unittest

from fake_desktop import PARAGRAPH, PASSWORD, SECTION, TERMINAL, FakeDesktop
from harness import CONVERTER, wrong

from hawwel import auto_convert, field_rules

TOOLKITS = ("gtk", "qt", "gecko")


def keys_of(text: str) -> str:
    """الزراير اللي اتكتب بيها الكلام. الفاصلة العربية في آخر الكلمة أصلها "," أو ";"، وI أصلها i"""
    return CONVERTER.to_arabic("i" if text == "I" else text).replace("؛", "ك").replace("،", "و")


class NoFiles(unittest.TestCase):
    """الاختبارات ما تكتبش في ملفات المستخدم"""

    def setUp(self):
        self.saved = []
        real = auto_convert.learned_words.save
        auto_convert.learned_words.save = lambda words: self.saved.append(list(words))
        self.addCleanup(setattr, auto_convert.learned_words, "save", real)


class TypingInAppsTests(NoFiles):
    def test_words_are_fixed_in_place(self):
        for toolkit in TOOLKITS:
            d = FakeDesktop(toolkit)
            self.assertEqual(d.type("lvpfh "), "مرحبا ")
            self.assertEqual(d.type("hgsghl ugd;l"), "مرحبا السلام ugd;l")
            self.assertEqual(d.type("\n"), "مرحبا السلام عليكم\n")
            self.assertEqual(d.field_.caret, len(d.field_.text))
            self.assertEqual(len(d.converted), 3)
            self.assertEqual(FakeDesktop(toolkit).type("هى فاث "), "in the ")

    def test_correct_text_is_never_edited(self):
        for toolkit in TOOLKITS:
            d = FakeDesktop(toolkit)
            text = "hello my friend, ازيك عامل ايه in Cairo 2026 "
            self.assertEqual(d.type(text), text)
            self.assertEqual(d.edits, [])

    def test_fast_typing_keeps_every_letter(self):
        """المستخدم بيكمّل كتابة واحنا بنبدّل الكلمة (أسرع كاتب في الدنيا بيكتب حرف كل 40ms تقريباً)"""
        sentence = "the meeting is in the morning please send me the file "
        for toolkit in TOOLKITS:
            for ms in range(16, 61):
                d = FakeDesktop(toolkit)
                got = d.type(wrong(sentence), every=ms / 1000)
                self.assertEqual(got, sentence, (toolkit, ms))
                self.assertEqual(d.field_.caret, len(got), (toolkit, ms))

    def test_middle_of_existing_text(self):
        for toolkit in TOOLKITS:
            d = FakeDesktop(toolkit, text="قبل  بعد")
            d.type("←←←←")
            self.assertEqual(d.type("lvpfh "), "قبل مرحبا  بعد")
            self.assertEqual(d.field_.caret, len("قبل مرحبا "))
            # في آخر كلمة موجودة: جزء من كلمة، فما يتلمسش
            d = FakeDesktop(toolkit, text="abc")
            self.assertEqual(d.type("lvpfh "), "abclvpfh ")
            # حتى لو اللي قبلها شبه أول الكلمة
            d = FakeDesktop(toolkit)
            d.type("hello " + "←" * 5)
            self.assertEqual(d.type("hgfdj "), "hhgfdj ello ")

    def test_backspace_and_retype(self):
        for toolkit in TOOLKITS:
            d = FakeDesktop(toolkit)
            self.assertEqual(d.type("lvpfh ⌫⌫"), "مرحب")
            self.assertEqual(d.type("ا "), "مرحبا ")
            d = FakeDesktop(toolkit)
            self.assertEqual(d.type("lvpfh ⌫⌫⌫⌫⌫⌫lvpfh "), "lvpfh ")
            self.assertEqual(self.saved[-1], ["lvpfh"])

    def test_non_breaking_space(self):
        """محررات الكلام في Firefox بتكتب المسافة اللي في آخر السطر حرف تاني"""
        self.assertEqual(FakeDesktop("gecko").type("lvpfh\u00a0"), "مرحبا\u00a0")
        self.assertEqual(FakeDesktop("gecko").type("هى\u00a0فاث\u00a0"), "in the\u00a0")

    def test_text_that_changed_behind_us(self):
        """البرنامج غيّر الكلمة بنفسه (تصحيح تلقائي): اللي في الخانة مش اللي تابعناه، فما نلمسش حاجة"""
        for toolkit in TOOLKITS:
            d = FakeDesktop(toolkit)
            d.type("lvpfh")
            d.field_.text = "Lvpfx"
            d.field_._publish()
            self.assertEqual(d.type(" "), "Lvpfx ")
            self.assertEqual(d.edits, [])

    def test_refused_edit_puts_the_word_back(self):
        d = FakeDesktop("gtk")
        d.field_.accepts_insert = False
        d.at(d.now + 0.4, lambda: setattr(d.field_, "accepts_insert", True))
        self.assertEqual(d.type("lvpfh "), "lvpfh ")
        self.assertEqual(d.converted, [])
        self.assertEqual(d.type("hello "), "lvpfh hello ")

    def test_random_sessions(self):
        """
        كتابة عشوائية بسرعات مختلفة ومسح وتنقّل: كل مسح بنعمله لازم يبقى كلمة كاملة وبدالها تحويلها، والمؤشر مكانه.
        """
        rnd = random.Random(11)
        words = ["lvpfh", "اثممخ", "hello", "مرحبا", "hgfdj", "فاث", "هى", "لاخخن", "a;vhW", "book", "كتاب", ";dt", "123"]
        edits = 0
        for i in range(450):
            d = FakeDesktop(TOOLKITS[i % 3])
            field = d.field_
            for _ in range(10):
                erase = "⌫" * (rnd.randint(1, 6) if rnd.random() < 0.25 else 0)
                erase_after = "⌫" * (rnd.randint(1, 4) if rnd.random() < 0.2 else 0)
                for keys in (rnd.choice(words) + erase, ("\n" if rnd.random() < 0.1 else " ") + erase_after):
                    after = field.text[field.caret:]
                    d.type(keys, every=lambda: rnd.uniform(0.03, 0.15))
                    self.assertEqual(field.text[field.caret:], after)  # اللي بعد المؤشر ما اتلمسش
                if rnd.random() < 0.1:
                    d.type(rnd.choice(("←", "→", "←←←")))
            for old, new, left, right in d.edits:
                self.assertIn(left, ("", " ", "\n"))
                self.assertIn(right, (" ", "\n"))
                self.assertEqual(len(old.split()), len(new.split()))
                self.assertEqual(keys_of(old), keys_of(new), (old, new))
            edits += len(d.edits)
        self.assertGreater(edits, 700)


class WhereTests(NoFiles):
    """فين نحوّل وفين لأ"""

    def untouched(self, keys="lvpfh ", **kw):
        d = FakeDesktop(**kw)
        self.assertEqual(d.type(keys), kw.get("text", "") + keys)
        self.assertEqual(d.edits, [])
        return d

    def test_password_fields_are_never_read(self):
        for kw in ({"role": PASSWORD}, {"name": "Password"}, {"name": "أدخل كلمة المرور"}):
            with self.subTest(kw):
                d = self.untouched(**kw)
                self.assertEqual(d.asked_for_text, 0)
                self.assertEqual((d.tracker.word, d.tracker.history), ("", []))

    def test_shown_password_stays_blocked(self):
        d = self.untouched(role=PASSWORD)
        d.field_.role = 79  # المستخدم ضغط "أظهر الباسورد"
        d.now += 60
        self.assertEqual(d.type("lvpfh "), "lvpfh lvpfh ")
        self.assertEqual(d.asked_for_text, 0)

    def test_field_that_becomes_a_password(self):
        d = FakeDesktop()
        d.type("lvpfh")
        d.field_.role = PASSWORD
        self.assertEqual(d.type(" "), "lvpfh ")
        self.assertEqual((d.asked_for_text, d.tracker.word), (0, ""))

    def test_excluded_apps(self):
        for app in ("gnome-terminal-server", "org.gnome.Console", "code", "org.kde.kate", "KeePassXC", "remmina",
                    "jetbrains-idea", "pinentry-gnome3", "gnome-terminal-", ""):
            with self.subTest(app):
                self.assertEqual(self.untouched(app=app).asked_for_text, 0)
        self.assertEqual(FakeDesktop(app="org.gnome.TextEditor").type("lvpfh "), "مرحبا ")

    def test_only_editable_text_fields(self):
        self.untouched(role=TERMINAL)
        self.untouched(interfaces=("org.a11y.atspi.Text",))  # Chrome وبرامج Electron
        self.untouched(focused=False)
        d = FakeDesktop()
        d.field_.states |= 1 << field_rules.STATE_READ_ONLY
        self.assertEqual(d.type("lvpfh "), "lvpfh ")

    def test_paragraph_inside_a_focused_editor(self):
        d = FakeDesktop("gecko", role=PARAGRAPH, focused=False, parent=(":1.7", "/editor"))
        d.add_field("/editor", role=SECTION)
        self.assertEqual(d.type("lvpfh "), "مرحبا ")
        d.fields[(":1.7", "/editor")].states &= ~(1 << field_rules.STATE_FOCUSED)
        self.assertEqual(d.type("lvpfh "), "مرحبا lvpfh ")

    def test_text_arriving_elsewhere_does_not_disturb(self):
        d = FakeDesktop()
        chat = d.add_field("/chat", focused=False)
        d.type("lvp")
        d.type("hello ", chat)
        self.assertEqual(d.type("fh "), "مرحبا ")

    def test_moving_to_another_field(self):
        d = FakeDesktop()
        other = d.add_field("/other")
        d.type("hgf")
        self.assertEqual(d.type("hello ", other), "hello ")
        self.assertEqual(d.type("hgfdj ", other), "hello البيت ")


class UndoTests(NoFiles):
    def test_shortcut_teaches(self):
        d = FakeDesktop()
        d.type("lvpfh ")
        self.assertTrue(d.tracker.manual_flip("lvpfh "))
        d.field_.edit(0, 6, "")
        d.field_.edit(0, 0, "lvpfh ")
        d.field_.caret = 6
        self.assertEqual(d.type("lvpfh "), "lvpfh lvpfh ")


class RulesTests(unittest.TestCase):
    def test_excluded_names(self):
        self.assertTrue(field_rules.is_excluded([]))
        self.assertTrue(field_rules.is_excluded(["", None]))
        self.assertTrue(field_rules.is_excluded(["Text Editor", "gnome-terminal-"]))
        for name in ("gedit", "Firefox", "soffice", "org.telegram.desktop", "Text Editor", "kwrite", "thunderbird", "gnome-text-edit"):
            self.assertFalse(field_rules.is_excluded([name]), name)


if __name__ == "__main__":
    unittest.main()
