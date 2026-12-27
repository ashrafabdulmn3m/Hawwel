"""
بيتابع الكلام اللي بيتكتب (الكلمة الحالية، واللي قبلها، والمسح والتعديل) ويقرر إمتى نحوّل.
من غير أي كيبورد أو شاشة، علشان نقدر نختبره. نفس TypingTracker.swift و TypingTracker.cs.

علشان ما يضايقش وانت بتعدّل:
  - Backspace بيمسح عادي (ما بيرجّعش التحويل). للتراجع: الاختصار العادي على طول، وحوّل بيتعلّم الكلمة.
  - لو مسحت كلمة اتحوّلت وكتبتها تاني زي ما كانت، يبقى قاصدها: مش هتتحوّل تاني.
  - لو المؤشر اتنقل (أسهم، ماوس، اختصار)، ما بنحوّلش غير لما نتأكد إن الكلمة كاملة مش جزء من كلمة.
"""

from __future__ import annotations

import time
from typing import Callable, Iterable

from .auto_planner import MAX_HISTORY, Change, Word, language_of, plan
from .converter import LayoutConverter
from .letters import SpellCheck
from .mixed_fix import State

MAX_IGNORED = 500
UNDO_SECONDS = 30


class TypingTracker:
    def __init__(self, ignored: Iterable[str] = (), now: Callable[[], float] = time.monotonic):
        self.word = ""  # الكلمة اللي بتتكتب دلوقتي (زي ما ظهرت على الشاشة)
        # الكلمات اللي قبلها على طول (بين كل واحدة والتانية مسافة واحدة، والمؤشر ما اتحرّكش)
        self.history: list[Word] = []
        self.state: State | None = None  # لغة الكلام اللي بيتكتب في الخانة دي
        # متأكدين إن الكلمة الحالية متابعينها من أولها (بدأت بعد مسافة/Enter إحنا شفناها)
        self.trusted = False
        self.ignored: list[str] = list(ignored)[-MAX_IGNORED:]  # كلام المستخدم مش عايزه يتحوّل (الأقدم الأول)
        self._ignored_set = set(self.ignored)
        # المؤشر اتنقل بالأسهم أو اختصار، يعني ممكن يكون في نص كلام (مش بالماوس في خانة جديدة)
        self._moved_in_text = False
        # الكلمة الحالية جاية من تحويل (المستخدم مسح المسافة بعدها): أصلها قبل التحويل
        self._word_original: str | None = None
        # المستخدم مسح في كلمة حوّلناها: لو كتبها تاني زي ما كانت، يبقى قاصدها
        self._rejected: str | None = None
        # آخر تحويل: لو المستخدم قلبه بالاختصار في خلال نص دقيقة، نتعلّم ما نحوّلهوش تاني
        self._recent: tuple[list[str], float] | None = None
        self._now = now

    # ---- الأحداث ----

    def reset(self, keep_context: bool = True, in_text: bool = True) -> None:
        """
        المؤشر ممكن يكون اتنقل: نبدأ كلمة جديدة ومش متأكدين هي بتبدأ منين.
        keep_context: نفس الخانة (لغة الكلام بتفضل). in_text: اتنقل جوّه الكلام (مش خانة أو برنامج تاني).
        """
        self.word = ""
        self.history = []
        self._word_original = None
        self.trusted = False
        self._moved_in_text = in_text
        if not keep_context:
            self.state = None
            self._rejected = None

    def type(self, text: str) -> None:
        self.word += text
        # رابط أو كلام طويل من غير مسافات
        if len(self.word) > 40:
            self.reset()

    def backspace(self) -> None:
        if not self.word:
            if self.history:
                # مسح المسافة: رجعنا لآخر الكلمة اللي قبلها
                previous = self.history.pop()
                self.word, self.state, self._word_original = previous
            else:
                self.trusted = False  # رجعنا لكلام ما شفناهوش وهو بيتكتب
                self._moved_in_text = True
            return
        self.word = self.word[:-1]
        if self._word_original is not None:
            self._rejected = self._word_original
            self._word_original = None

    def finish(self, is_space: bool, enabled: bool, converter: LayoutConverter, caps_lock: bool = False,
               keyboard_stays: bool = False, text_before: str | None = None,
               spell: SpellCheck | None = None) -> Change | None:
        """
        الكلمة خلصت بمسافة أو سطر جديد. بيرجّع التبديل المطلوب (لو فيه).
        text_before: اللي مكتوب في الخانة قبل ما الكلمة تبدأ (أو بعد أول كام حرف منها)، None لو مش معروف.
        """
        done = Word(self.word, self.state, self._word_original)
        change = self._decide(converter, caps_lock, keyboard_stays, text_before, spell) if enabled and self.word else None

        if not is_space or not self.word:
            self.history = []  # سطر جديد أو مسافتين ورا بعض: مش هنرجع للي قبل كده
        elif change:
            again = min(len(self.history), len(change.old) - 1)
            self.history = self.history[:len(self.history) - again]
            self.history += [Word(new, done.before, old) for old, new in zip(change.old, change.new)]
        elif self.trusted:
            self.history.append(done)
        else:
            self.history = []
        self.history = self.history[-MAX_HISTORY:]
        self.word = ""
        self._word_original = None
        self.trusted = True  # الكلمة الجاية بتبدأ بعد الزرار ده على طول
        self._moved_in_text = False
        return change

    def _decide(self, converter: LayoutConverter, caps_lock: bool, keyboard_stays: bool, text_before: str | None,
                spell: SpellCheck | None) -> Change | None:
        retyped = self._rejected == self.word
        self._rejected = None
        if self._word_original is not None:
            return None  # إحنا اللي كاتبينها
        # مسح الكلمة اللي حوّلناها وكتبها تاني زي ما كانت: قاصدها، ومش هنحوّلها تاني
        if retyped:
            self._learn([self.word])
            return None

        space = -1  # آخر مسافة في اللي قبل المؤشر
        if text_before is not None:
            space = len(text_before) - 1
            while space >= 0 and not text_before[space].isspace():
                space -= 1

        if not self.trusted:
            # المؤشر اتنقل: نتأكد إن الكلمة كاملة، مش آخر جزء من كلمة موجودة
            if text_before is not None:
                # ممكن أول كام حرف من الكلمة نفسها يكونوا وصلوا الخانة
                if not self.word.startswith(text_before[space + 1:]):
                    return None
                self.trusted = True
            elif self._moved_in_text:
                return None

        start = self.state
        if start is None and text_before is not None and space >= 0:
            lang = language_of(text_before[:space])
            if lang:
                start = State(lang, False)

        change, self.state = plan(self.word, self.history if self.trusted else [], start, converter, caps_lock,
                                  self._ignored_set, keyboard_stays, spell)
        if change:
            self._recent = (change.old, self._now())
        return change

    # ---- التعلّم ----

    def manual_flip(self, result: str) -> bool:
        """
        المستخدم قلب الكلام بالاختصار: لو قلب حاجة إحنا لسه محوّلينها، يبقى مش عايزها تتحوّل.
        بيرجّع True لو اتعلّم حاجة.
        """
        if self._recent is None or self._now() - self._recent[1] >= UNDO_SECONDS:
            return False
        undone = [w for w in result.split() if w in self._recent[0]]
        if not undone:
            return False
        self._learn(undone)
        self._recent = None
        self.state = None
        return True

    def _learn(self, words: list[str]) -> None:
        self.ignored = ([w for w in self.ignored if w not in words] + words)[-MAX_IGNORED:]
        self._ignored_set = set(self.ignored)
