"""
الاختصارين من أول الضغطة لحد اللصق، على خانة وهمية بتفهم الأسهم والنسخ واللصق بس.
محتاج PySide6 (من requirements.txt)، ومن غيرها الاختبارات دي بتتفوّت.
"""

import unittest
from types import SimpleNamespace
from unittest import mock

from harness import KeyBox

try:
    import PySide6.QtCore  # noqa: F401
except ImportError:
    raise unittest.SkipTest("PySide6 is not installed")

from hawwel import engine
from hawwel.engine import CONVERTED, FIX_MIXED, FLIP, NO_SELECTION, NO_TOOLS, READY


class FakeSystem:
    """بديل system.py: الـ clipboard والزراير واصلين بـ KeyBox"""

    def __init__(self, box: KeyBox, clipboard: str = "قديم", app: str = "gedit", copies: bool = True):
        self.box, self.clipboard, self.app, self.copies = box, clipboard, app, copies
        self.pressed: list[tuple] = []

    def missing_tools(self):
        return []

    def caps_lock_on(self):
        return False

    def wait_for_release(self):
        pass

    def active_app(self):
        return self.app

    def is_terminal(self, app):
        return app == "xterm"

    def can_select_with_keys(self, app):
        return app not in ("xterm", "gimp")

    def display_name(self, app):
        return app

    def clipboard_get(self):
        return self.clipboard

    def clipboard_set(self, text):
        self.clipboard = text

    def press_combo(self, *keys):
        self.pressed.append(keys)
        box = self.box
        start, end = sorted((box.anchor, box.caret))
        if keys == ("ctrl", "c"):
            if box.selected and self.copies:
                self.clipboard = box.selected
        elif keys == ("ctrl", "v"):
            box.text = box.text[:start] + self.clipboard + box.text[end:]
            box.caret = box.anchor = start + len(self.clipboard)
        elif keys[:2] == ("ctrl", "shift") and keys[2] in ("left", "right"):
            box.extend(keys[2] == "left")
        elif keys == ("shift", "home"):
            line = box.text.rfind("\n", 0, max(box.anchor, box.caret)) + 1
            box.anchor, box.caret = max(box.anchor, box.caret), line
        elif keys == ("shift", "end"):
            line = box.text.find("\n", box.caret)
            box.caret = len(box.text) if line < 0 else line
        elif keys in (("left",), ("right",)):
            box.collapse(keys == ("left",))


class EngineTests(unittest.TestCase):
    def run_engine(self, box, mode=FLIP, last_word=True, **kw):
        system = FakeSystem(box, **kw)
        records, flips = [], []
        stats = SimpleNamespace(record=lambda *args: records.append(args))
        with mock.patch.object(engine, "system", system), mock.patch.object(engine.time, "sleep"):
            e = engine.Engine(stats, SimpleNamespace(convert_last_word=last_word))
            e.on_flip = flips.append
            result = e._convert(mode, False)
        self.assertEqual(system.clipboard, kw.get("clipboard", "قديم"))  # الـ clipboard بيرجع زي ما كان
        self.system, self.records, self.flips = system, records, flips
        return result

    @staticmethod
    def boxes(text, **kw):
        return [KeyBox(text, rtl, gtk=gtk, **kw) for gtk in (False, True) for rtl in (False, True)]

    def test_selected_text(self):
        for box in self.boxes("one lvpfh two"):
            box.anchor, box.caret = 4, 9
            self.assertEqual(self.run_engine(box), CONVERTED)
            self.assertEqual(box.text, "one مرحبا two")
            self.assertEqual(self.records, [(5, True, "gedit")])
            self.assertEqual(self.flips, ["مرحبا"])

    def test_last_word(self):
        for box in self.boxes("one lvpfh "):
            self.assertEqual(self.run_engine(box), CONVERTED)
            self.assertEqual((box.text, box.caret), ("one مرحبا ", 10))
        for box in self.boxes("انا ;dt two", caret=7):
            self.assertEqual(self.run_engine(box), CONVERTED)
            self.assertEqual(box.text, "انا كيف two")

    def test_last_word_is_off(self):
        for box in self.boxes("one lvpfh"):
            self.assertEqual(self.run_engine(box, last_word=False), NO_SELECTION)
            self.assertEqual((box.text, box.caret, box.selected), ("one lvpfh", 9, ""))
            self.assertEqual(self.system.pressed, [("ctrl", "c")])

    def test_nothing_there(self):
        for box in self.boxes(""):
            for mode in (FLIP, FIX_MIXED):
                self.assertEqual(self.run_engine(box, mode), NO_SELECTION)
                self.assertEqual(box.text, "")

    def test_fix_selected_text(self):
        text = "انا اسمي شساقشب وشغال"
        for box in self.boxes(text):
            box.anchor = 0
            self.assertEqual(self.run_engine(box, FIX_MIXED), CONVERTED)
            self.assertEqual(box.text, "انا اسمي ashraf وشغال")
            self.assertEqual(self.flips, [])

    def test_fix_the_line_before_the_caret(self):
        for box in self.boxes("lvpfh first\nthis is hglav,u"):
            self.assertEqual(self.run_engine(box, FIX_MIXED), CONVERTED)
            self.assertEqual(box.text, "lvpfh first\nthis is المشروع")

    def test_fix_finds_nothing_wrong(self):
        text = "please send me the file"
        for box in self.boxes(text):
            self.assertEqual(self.run_engine(box, FIX_MIXED), READY)
            self.assertEqual((box.text, box.caret, box.selected), (text, len(text), ""))
            self.assertEqual(self.records, [])

    def test_password_field(self):
        """النسخ مقفول فيها: ما نلمسهاش، وما نحددش السطر"""
        for box in self.boxes("lvpfh secret"):
            for mode in (FLIP, FIX_MIXED):
                self.assertEqual(self.run_engine(box, mode, copies=False), NO_SELECTION)
                self.assertEqual((box.text, box.caret, box.selected), ("lvpfh secret", 12, ""))
                self.assertNotIn(("shift", "home"), self.system.pressed)

    def test_apps_where_arrows_do_other_things(self):
        for app in ("xterm", "gimp"):
            box = KeyBox("one lvpfh", False)
            self.assertEqual(self.run_engine(box, app=app), NO_SELECTION)
            self.assertEqual(len(self.system.pressed), 1)

    def test_missing_tools(self):
        with mock.patch.object(engine, "system", SimpleNamespace(missing_tools=lambda: ["xclip"])):
            self.assertEqual(engine.Engine(None, None)._convert(FLIP, False), NO_TOOLS)


if __name__ == "__main__":
    unittest.main()
