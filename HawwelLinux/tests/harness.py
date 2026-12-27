"""أدوات الاختبارات: خانات وهمية بنكتب فيها زي المستخدم."""

from __future__ import annotations

import sys
import unicodedata
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from hawwel.converter import CONVERTER, is_to_arabic  # noqa: E402
from hawwel.last_word import find_word_with_keys, word_length  # noqa: E402
from hawwel.typing_tracker import TypingTracker  # noqa: E402


def wrong(text: str) -> str:
    """اللي بيظهر لو كتبت الكلام ده وناسي تغيّر الكيبورد (أو العكس)"""
    return " ".join(CONVERTER.to_arabic(w) if is_to_arabic(w) else CONVERTER.to_english(w) for w in text.split(" "))


def dictionary(*words: str):
    """قاموس صغير بديل لقاموس الجهاز (اللي مش موجود على كل الأجهزة)"""
    return lambda word, lang: word in words


class TypedField:
    """خانة بتوصّل كل زرار لـ TypingTracker وبتنفّذ التحويل، من غير أي برنامج أو D-Bus."""

    def __init__(self, text: str = "", ignored=(), readable: bool = True, keyboard_stays: bool = False, spell=None):
        self.text = text
        self.now = 1000.0
        self.tracker = TypingTracker(ignored, lambda: self.now)
        self.readable = readable  # البرنامج بيقول لنا اللي قبل المؤشر؟
        self.keyboard_stays = keyboard_stays
        self.spell = spell
        self.changes = []
        self.wrong_delete: str | None = None  # كلام اتمسح غلط (المفروض تفضل فاضية دايماً)

    def type(self, keys: str) -> "TypedField":
        """بيكتب زرار زرار. "⌫" = مسح، "←" = سهم، "🖱" = ضغطة ماوس، "\\n" = Enter"""
        for key in keys:
            if key == "⌫":
                self.tracker.backspace()
                self.text = self.text[:-1]
            elif key == "←":
                self.tracker.reset()
            elif key == "🖱":
                self.tracker.reset(keep_context=False, in_text=False)
            elif key in " \n":
                self._end(key)
            else:
                self.tracker.type(key)
                self.text += key
        return self

    def _end(self, key: str) -> None:
        word = self.tracker.word
        before = self.text[:len(self.text) - len(word)] if self.text.endswith(word) else self.text
        change = self.tracker.finish(key == " ", True, CONVERTER, False, self.keyboard_stays,
                                     before if self.readable else None, self.spell)
        if change:
            self.changes.append(change)
            old = " ".join(change.old)
            if not self.text.endswith(old):
                self.wrong_delete = f'"{self.text}" ← "{old}"'
            self.text = self.text[:len(self.text) - len(old)] + " ".join(change.new)
        self.text += key

    def press_shortcut(self) -> "TypedField":
        """الاختصار العادي على طول بعد التحويل: بيقلب آخر كلمة ويبلّغ المتابعة"""
        n = word_length(self.text)
        flipped = CONVERTER.convert(self.text[len(self.text) - n:])
        self.text = self.text[:len(self.text) - n] + flipped
        self.tracker.reset()
        self.tracker.manual_flip(flipped)
        return self


class KeyBox:
    """
    خانة بتفهم الأسهم وبس. Ctrl+Shift+سهم بيقف عند الرموز، وفي السطر العربي الشمال = لقدّام.
    gtk: برامج GNOME بتعدّي الرموز، وCtrl+يمين فيها بيقف في آخر الكلمة مش أول اللي بعدها.
    """

    def __init__(self, text: str, rtl: bool, caret: int | None = None, gtk: bool = False):
        self.text, self.rtl, self.gtk = text, rtl, gtk
        self.caret = self.anchor = len(text) if caret is None else caret

    @property
    def selected(self) -> str:
        return self.text[min(self.anchor, self.caret):max(self.anchor, self.caret)]

    def extend(self, left: bool) -> str | None:
        self.caret = self._next(self.caret) if left == self.rtl else self._previous(self.caret)
        return self.selected or None

    def collapse(self, left: bool) -> None:
        if self.anchor != self.caret:
            self.caret = (max if left == self.rtl else min)(self.anchor, self.caret)
        elif left == self.rtl:
            self.caret = min(self.caret + 1, len(self.text))
        else:
            self.caret = max(self.caret - 1, 0)
        self.anchor = self.caret

    def find(self):
        return find_word_with_keys(self.extend, self.collapse)

    def _kind(self, c: str) -> int:
        if c.isspace():
            return 0
        if c.isalnum() or unicodedata.category(c) == "Mn":
            return 1
        return 0 if self.gtk else 2

    def _previous(self, i: int) -> int:
        while i > 0 and self._kind(self.text[i - 1]) == 0:
            i -= 1
        if i:
            kind = self._kind(self.text[i - 1])
            while i > 0 and self._kind(self.text[i - 1]) == kind:
                i -= 1
        return i

    def _next(self, i: int) -> int:
        n = len(self.text)

        def skip_spaces(i: int) -> int:
            while i < n and self._kind(self.text[i]) == 0:
                i += 1
            return i

        if self.gtk:
            i = skip_spaces(i)
        if i < n and (kind := self._kind(self.text[i])):
            while i < n and self._kind(self.text[i]) == kind:
                i += 1
        return i if self.gtk else skip_spaces(i)
