"""كل نص في الواجهة موجود بالعربي والإنجليزي."""

import json
import re
import unittest

from harness import ROOT

STRINGS = json.loads((ROOT / "hawwel/data/strings.json").read_text(encoding="utf-8"))


class StringsTests(unittest.TestCase):
    def test_both_languages(self):
        for key, value in STRINGS.items():
            with self.subTest(key):
                self.assertTrue(value["en"].strip() and value["ar"].strip())
                self.assertEqual(*(sorted(re.findall(r"\{\d\}", value[lang])) for lang in ("en", "ar")))

    def test_used_keys_exist(self):
        code = "".join((ROOT / f"hawwel/{name}.py").read_text(encoding="utf-8") for name in ("app", "ui", "i18n"))
        used = set(re.findall(r'"((?:about|act|badge|common|day|err|home|menu|sc|set|side|sub|tab|time|tray|try)\.[\w.]+)"', code))
        self.assertGreater(len(used), 80)
        self.assertEqual(sorted(k for k in used - set(STRINGS) if not k.endswith(".png")), [])


if __name__ == "__main__":
    unittest.main()
