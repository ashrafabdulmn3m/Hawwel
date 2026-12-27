"""
نسخة وهمية من atspi.Desktop: مستخدم بيكتب بسرعة في خانة، والبرنامج بيبلّغنا ويرد علينا بنفس طريقة كل مكتبة واجهات.

  gtk:   التعديل بيحصل على طول والمؤشر بيفضل مكانه.
  qt:    خانة السطر الواحد بتتكتب من الأول مع كل تعديل، والمؤشر بيروح للآخر.
  gecko: (Firefox) بيرد "تمام" قبل ما يعدّل فعلاً، والردود بتيجي من نسخة متأخرة شوية، والمؤشر بيروح مكان التعديل.

الوقت وهمي: كل سؤال بياخد 2ms، وفي النص المستخدم ممكن يكون كتب حروف تانية.
"""

from __future__ import annotations

import heapq
import itertools
from collections import deque

import harness  # noqa: F401 — بيظبط مكان hawwel

from hawwel.auto_convert import Follower
from hawwel.field_rules import STATE_EDITABLE, STATE_FOCUSED, App, Field, Snapshot, TextEvent
from hawwel.typing_tracker import TypingTracker

TRIP = 0.001  # السؤال أو الرد بياخد قد إيه في السكة
ENTRY, PARAGRAPH, SECTION, PASSWORD, TERMINAL = 79, 73, 85, 40, 60
_EDITABLE_TEXT = ("org.a11y.atspi.Accessible", "org.a11y.atspi.Text", "org.a11y.atspi.EditableText")


class FakeField:
    def __init__(self, desktop: "FakeDesktop", source: tuple, text: str, role: int = ENTRY, interfaces=_EDITABLE_TEXT,
                 name: str = "", focused: bool = True, parent: tuple | None = None):
        self.desktop, self.source, self.role, self.interfaces, self.name = desktop, source, role, interfaces, name
        self.states = 1 << STATE_EDITABLE | focused << STATE_FOCUSED
        self.parent = parent
        self.text, self.caret = text, len(text)  # اللي على الشاشة فعلاً
        self.seen = (text, self.caret)  # اللي البرنامج بيرد بيه (متأخر شوية في gecko)
        self.accepts_insert = True

    # ---- المستخدم ----

    def key(self, key: str) -> None:
        if key == "⌫":
            if self.caret:
                self._change(self.caret - 1, 1, "")
        elif key in ("←", "→"):
            self.caret = max(0, self.caret - 1) if key == "←" else min(len(self.text), self.caret + 1)
            self._publish()
        else:
            self._change(self.caret, 0, key)

    # ---- أي تعديل: من المستخدم أو من حوّل ----

    def _change(self, start: int, length: int, new: str, events: bool = True) -> None:
        old = self.text[start:start + length]
        self.text = self.text[:start] + new + self.text[start + length:]
        self.caret = start + len(new)
        if events:
            if old:
                self._publish(TextEvent(self.source, False, start, old, len(old)))
            if new:
                self._publish(TextEvent(self.source, True, start, new, len(new)))
        self._publish()

    def _publish(self, event: TextEvent | None = None) -> None:
        after, desktop = (self.text, self.caret), self.desktop

        def arrive() -> None:
            self.seen = after
            if event:
                desktop.at(desktop.now + TRIP, lambda: desktop.events.append(event))

        if desktop.toolkit == "gecko":
            desktop.at(desktop.now + 0.006, arrive)
        else:
            arrive()

    def edit(self, start: int, length: int, new: str) -> None:
        """DeleteText أو InsertText"""
        if new and not self.accepts_insert:
            return
        toolkit, caret = self.desktop.toolkit, self.caret
        if toolkit == "qt":
            old = self.text
            self._change(start, length, new, events=False)
            self.caret = len(self.text)
            for inserted, text in ((False, old), (True, self.text)):
                if text:
                    self._publish(TextEvent(self.source, inserted, 0, text, len(text)))
            self._publish()
            return
        self._change(start, length, new)
        if toolkit == "gtk":
            if caret >= start + length:
                self.caret = caret - length + len(new)
            self._publish()

    def move_caret(self, offset: int) -> None:
        self.caret = min(max(offset, 0), len(self.text))
        self._publish()


class FakeDesktop:
    """turned_on وfileno مش محتاجينهم هنا: بنختبر Follower من غير الـ thread بتاعه."""

    def __init__(self, toolkit: str = "gtk", app: str = "TextEditor", text: str = "", **field):
        self.toolkit, self.app_name = toolkit, app
        self.now = 100.0
        self.events: deque[TextEvent] = deque()
        self.edits: list[tuple] = []  # (الكلام اللي حوّل مسحه، واللي كتبه مكانه)
        self.asked_for_text = 0
        self._queue: list = []
        self._order = itertools.count()
        self.fields: dict[tuple, FakeField] = {}
        self.field_ = self.add_field(text=text, **field)

        self.converted = []
        self.caps_lock = False
        self.tracker = TypingTracker((), lambda: self.now)
        self.follower = Follower(self, self.tracker, lambda change, app: self.converted.append((change, app)),
                                 lambda: self.caps_lock, lambda: self.now, self._pass)

    def add_field(self, path: str = "/field", **kw) -> FakeField:
        source = (":1.7", path)
        self.fields[source] = FakeField(self, source, kw.pop("text", ""), **kw)
        return self.fields[source]

    # ---- الوقت ----

    def at(self, when: float, action) -> None:
        heapq.heappush(self._queue, (when, next(self._order), action))

    def _pass(self, seconds: float) -> None:
        until = self.now + seconds
        while self._queue and self._queue[0][0] <= until:
            when, _, action = heapq.heappop(self._queue)
            self.now = max(self.now, when)
            action()
        self.now = until

    def type(self, keys: str, field: FakeField | None = None, every: float = 0.05) -> str:
        """المستخدم بيكتب زرار كل `every` ثانية، وحوّل شغّال في نفس الوقت. بيرجّع اللي على الشاشة في الآخر."""
        field = field or self.field_
        pause = every if callable(every) else lambda: every
        when = self.now
        for key in keys:
            when += pause()
            self.at(when, lambda key=key: field.key(key))
        while self._queue or self.events:
            event = self.next_event()
            if event:
                self.follower.on_event(event)
            else:
                self._pass(max(0.0, self._queue[0][0] - self.now) if self._queue else 0)
        return field.text

    # ---- نفس دوال atspi.Desktop ----

    def next_event(self):
        return self.events.popleft() if self.events else None

    def drop_events(self, source):
        self.events = deque(e for e in self.events if e.source != source)

    def _ask(self, answer):
        self._pass(TRIP)
        value = answer()
        self._pass(TRIP)
        return value

    def app(self, source):
        return self._ask(lambda: App((self.app_name,) if self.app_name else (), {"gtk": "GTK", "qt": "Qt", "gecko": "Gecko"}[self.toolkit], 1))

    def field(self, source):
        f = self.fields[source]
        return self._ask(lambda: Field(f.role, f.states, f.interfaces, f.name))

    def snapshot(self, source):
        f = self.fields[source]
        return self._ask(lambda: Snapshot(f.role, f.states, len(f.seen[0]), f.seen[1]))

    def states(self, source):
        return self._ask(lambda: self.fields[source].states)

    def parent(self, source):
        return self._ask(lambda: self.fields[source].parent)

    def text(self, source, start, end):
        self.asked_for_text += 1
        return self._ask(lambda: self.fields[source].seen[0][start:end])

    def replace(self, source, start, length, new, toolkit, caret):
        def apply():
            f = self.fields[source]
            self.edits.append((f.text[start:start + length], new, f.text[start - 1:start], f.text[start + length:][:1]))
            f.edit(start, length, "")
            f.edit(start, 0, new)
            if caret is not None:
                f.move_caret(caret)
        self._ask(apply)

    def insert(self, source, start, text, toolkit):
        self._ask(lambda: self.fields[source].edit(start, 0, text))

    def set_caret(self, source, offset):
        self._ask(lambda: self.fields[source].move_caret(offset))
