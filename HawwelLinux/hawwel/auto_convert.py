"""
(بيتا) التحويل التلقائي وانت بتكتب: بعد كل كلمة (مسافة أو سطر جديد) بنشوف هل اتكتبت بالكيبورد الغلط، ولو أيوه
بنصلّحها في مكانها.

لينكس (وخصوصاً Wayland) مش بيسمح لبرنامج يسمع الكيبورد، وده كويس. فبنستخدم خدمة الـ accessibility: الخانة نفسها
بتقول إيه اللي اتكتب فيها، وبنطلب منها تغيّر الكلمة. يعني مفيش زراير بتتسمع ولا بتتبعت.

الخصوصية: آخر كام كلمة في الذاكرة بس علشان نقارن بيهم. مفيش حاجة بتتحفظ غير الكلمات اللي المستخدم تراجع عن
تحويلها، ومفيش حاجة بتتبعت. بنسأل عن الخانة قبل ما نقرا منها أي حرف: لو باسورد أو مش متأكدين، ما بنتابعهاش خالص.
"""

from __future__ import annotations

import os
import select
import socket
import threading
import time
from collections import OrderedDict, deque
from typing import Callable

from . import field_rules, learned_words, system
from .auto_planner import Change
from .converter import CONVERTER
from .field_rules import App, Snapshot, TextEvent
from .language_model import shared
from .speller import SPELLER
from .typing_tracker import TypingTracker

OFF, STARTING, ON, UNAVAILABLE = "off", "starting", "on", "unavailable"

_SPACES = " \u00a0"
_NEW_LINES = "\n\r\u2028\u2029"
_CONTEXT = 400  # كام حرف قبل الكلمة بنقراهم علشان نعرف لغة الكلام
_MAX_KNOWN = 300
_RECHECK = 5.0  # خانة ما نفعتش (لسه مقفولة للكتابة مثلاً): نسأل عنها تاني بعد كام ثانية
_EDIT_TIMEOUT = 0.5


class Follower:
    """
    بيتابع أحداث الكتابة ويصلّح الكلمات. مش بيكلّم D-Bus بنفسه: desktop هو atspi.Desktop، أو نسخة وهمية في الاختبارات.
    """

    def __init__(self, desktop, tracker: TypingTracker, on_convert: Callable[[Change, App], None],
                 caps_lock: Callable[[], bool] = system.caps_lock_on, now: Callable[[], float] = time.monotonic,
                 sleep: Callable[[float], None] = time.sleep):
        self._desktop = desktop
        self._tracker = tracker
        self._on_convert = on_convert
        self._caps_lock = caps_lock
        self._now = now
        self._sleep = sleep

        self._source: tuple | None = None  # الخانة اللي بنتابعها
        self._app = App((), "", None)  # والبرنامج بتاعها
        self._caret: int | None = None  # المفروض المؤشر يبقى فين لو المستخدم كمّل كتابة
        self._focus: tuple | None = None  # العنصر اللي عليه الكيبورد: الخانة نفسها، أو المحرر اللي حواليها
        self._apps: OrderedDict[str, App] = OrderedDict()
        # الخانات اللي سألنا عنها: ينفع نتابعها؟ ولحد إمتى الرد ده صالح
        self._known: OrderedDict[tuple, tuple[bool, float]] = OrderedDict()

    def on_event(self, event: TextEvent) -> None:
        source = event.source
        if source != self._source:
            # كلام بيتغيّر في مكان تاني (رسالة وصلت مثلاً): ما يأثرش على اللي بيتكتب دلوقتي
            if not self._can_follow(source) or not self._find_focus(source):
                return
            self._source, self._app, self._caret = source, self._app_of(source), None
            self._tracker.reset(keep_context=False, in_text=True)
        if event.inserted:
            self._inserted(event)
        else:
            self._deleted(event)

    # ---- الكتابة والمسح ----

    def _inserted(self, event: TextEvent) -> None:
        text = event.text
        if event.start != self._caret:
            self._tracker.reset()  # أول حرف في الخانة، أو المؤشر اتنقل
        self._caret = event.start + event.length
        if len(text) == 1 and text in _SPACES + _NEW_LINES:
            self._finish(event)
        elif len(text) == event.length <= 2 and all(c.isprintable() and not c.isspace() and c <= "\uffff" for c in text):
            self._tracker.type(text)
        else:
            self._tracker.reset()  # لصق، أو البرنامج كمّل الكلمة بنفسه

    def _deleted(self, event: TextEvent) -> None:
        if event.start + event.length == self._caret and event.length <= 50:
            for _ in range(event.length):
                self._tracker.backspace()
        else:
            self._tracker.reset()
        self._caret = event.start

    # ---- التحويل ----

    def _finish(self, event: TextEvent) -> None:
        tracker, source = self._tracker, self._source
        is_space = event.text in _SPACES
        if not tracker.word:
            tracker.finish(is_space, True, CONVERTER, keyboard_stays=True)
            return

        field = self._desktop.snapshot(source)
        for _ in range(5):
            if field is None or field.caret > event.start:
                break
            self._sleep(0.01)  # البرنامج بلّغنا بالمسافة قبل ما يحرّك المؤشر
            field = self._desktop.snapshot(source)
        if field is None or not self._still_ok(field):
            self._forget()
            return

        # الكلام الحقيقي اللي في الخانة، من قبل الكلمة لحد المؤشر: لازم يطابق اللي تابعناه بالظبط
        after = field.caret - event.start  # المسافة، وأي حاجة اتكتبت بعدها لحد دلوقتي
        text = self._desktop.text(source, max(0, event.start - _CONTEXT), field.caret) if 1 <= after <= 50 else None
        head = text[:-after] if text else ""
        if not text or len(text) < after or text[-after] not in _SPACES + _NEW_LINES or not head.endswith(tracker.word):
            tracker.reset()
            return

        before = head[:-len(tracker.word)]
        whole = not before or before[-1].isspace()  # غير كده ده جزء اتكتب في آخر كلمة موجودة
        learned = tracker.ignored
        change = tracker.finish(is_space, whole, CONVERTER, self._caps_lock(), keyboard_stays=True, text_before=before)
        if tracker.ignored is not learned:
            learned_words.save(tracker.ignored)
        if change is None:
            return
        old = " ".join(change.old)
        if not head.replace("\u00a0", " ").endswith(old) or not self._replace(field, event.start - len(old), old, change,
                                                                             text[-after:]):
            tracker.reset()
            self._caret = None
            return
        self._on_convert(change, self._app)

    def _replace(self, field: Snapshot, start: int, old: str, change: Change, rest: str) -> bool:
        """بيبدّل الكلمة وبيتأكد إنها اتبدّلت. rest: المسافة، وأي حاجة اتكتبت بعدها."""
        desktop, source = self._desktop, self._source
        toolkit = self._app.toolkit
        new = " ".join(change.new)
        moves_caret = toolkit.lower() in ("qt", "gecko")
        desktop.replace(source, start, len(old), new, toolkit, field.caret + len(new) - len(old) if moves_caret else None)

        # متصفح Firefox بيرد قبل ما يعمل التغيير فعلاً، فبنستنى لحد ما نشوفه
        deadline = self._now() + _EDIT_TIMEOUT
        while True:
            seen = desktop.snapshot(source)
            desktop.drop_events(source)  # أحداث التبديل نفسه، واللي اتكتب قبل ما نسأل (هناخده من النص)
            if seen is None:
                return False
            caret = seen.count - (field.count - field.caret)  # اللي بعد المؤشر ما اتغيّرش
            text = desktop.text(source, start, caret) or ""
            if text.startswith(new + rest[0]):
                break
            if self._now() >= deadline:
                # الكلمة اتمسحت والجديدة ما اتكتبتش: نرجّع القديمة
                if seen.count == field.count - len(old) and text.startswith(rest[0]):
                    desktop.insert(source, start, old, toolkit)
                return False
            self._sleep(0.015)

        if seen.caret != caret:
            desktop.set_caret(source, caret)
        self._caret = caret
        typed = text[len(new) + 1:]  # المستخدم كمّل كتابة واحنا بنبدّل
        if any(c.isspace() for c in typed):
            self._tracker.reset()
        elif typed:
            self._tracker.type(typed)
        return True

    # ---- الخانة ----

    def _can_follow(self, source: tuple) -> bool:
        """بنسأل قبل ما نقرا أي حاجة من الخانة"""
        known = self._known.get(source)
        if known and self._now() < known[1]:
            return known[0]
        app = self._app_of(source)
        if app.pid != os.getpid() and field_rules.is_excluded(app.names):
            return self._remember(source, False, float("inf") if app.names else self._now() + _RECHECK)
        field = self._desktop.field(source)
        kind = field_rules.classify(*field) if field else field_rules.UNKNOWN
        # خانة باسورد بتفضل ممنوعة حتى لو المستخدم ضغط "أظهر الباسورد"
        lasts = _RECHECK if kind == field_rules.UNKNOWN else float("inf")
        return self._remember(source, kind == field_rules.TEXT, self._now() + lasts)

    def _app_of(self, source: tuple) -> App:
        app = self._apps.get(source[0])
        if app is None:
            app = self._desktop.app(source)
            if app.names:
                self._apps[source[0]] = app
                _trim(self._apps)
        return app

    def _remember(self, source: tuple, ok: bool, until: float) -> bool:
        self._known[source] = (ok, until)
        self._known.move_to_end(source)
        _trim(self._known)
        return ok

    def _still_ok(self, field: Snapshot) -> bool:
        """قبل التحويل على طول: لسه مش باسورد، ولسه الكيبورد عليها"""
        if field.role == field_rules.ROLE_PASSWORD:
            self._remember(self._source, False, float("inf"))
            return False
        states = field.states if self._focus == self._source else self._desktop.states(self._focus)
        return states is not None and field_rules.has_state(states, field_rules.STATE_FOCUSED)

    def _find_focus(self, source: tuple) -> bool:
        """محررات الكلام في المواقع: الكيبورد على المحرر كله، والكلام بيتكتب في فقرة جوّاه"""
        item: tuple | None = source
        for _ in range(7):
            states = self._desktop.states(item)
            if states is None:
                return False
            if field_rules.has_state(states, field_rules.STATE_FOCUSED):
                self._focus = item
                return True
            item = self._desktop.parent(item)
            if item is None:
                return False
        return False

    def _forget(self) -> None:
        self._tracker.reset(keep_context=False)
        self._source = self._caret = self._focus = None


def _trim(known: OrderedDict) -> None:
    while len(known) > _MAX_KNOWN:
        known.popitem(last=False)


class AutoConvert:
    """بيشغّل Follower على thread لوحده. الـ callbacks بتتنادى من الـ thread ده."""

    def __init__(self, on_convert: Callable[[Change, App], None], on_state: Callable[[str, bool], None]):
        """on_state: (الحالة، هل إحنا اللي شغّلنا خدمة الـ accessibility)"""
        self._on_convert = on_convert
        self._on_state = on_state
        self._worker: _Worker | None = None
        self._last: threading.Thread | None = None

    def start(self, turned_on: bool = False) -> None:
        """turned_on: إحنا اللي شغّلنا خدمة الـ accessibility (من مرة فاتت)"""
        if self._worker is None:
            self._worker = _Worker(self._on_convert, self._on_state, turned_on, self._last)

    def stop(self, restore: bool = False) -> None:
        """restore: الميزة اتقفلت (مش البرنامج)، فنرجّع خدمة الـ accessibility مقفولة لو إحنا اللي شغّلناها"""
        if self._worker:
            self._worker.stop(restore)
            self._last = self._worker.thread
            self._worker = None

    def note_manual_flip(self, result: str) -> None:
        """المستخدم قلب الكلام بالاختصار (Engine بيبلّغنا)"""
        worker = self._worker
        if worker:
            worker.flipped(result)


class _Worker:
    def __init__(self, on_convert, on_state, turned_on: bool, previous: threading.Thread | None):
        self._on_convert = on_convert
        self._on_state = on_state
        self._turned_on = turned_on
        self._stopped = self._restore = False
        self._flips: deque[str] = deque()  # من أي thread
        self._wake_out, self._wake_in = socket.socketpair()
        self._wake_out.setblocking(False)
        self._tracker = TypingTracker(learned_words.load())
        self.thread = threading.Thread(target=self._run, args=(previous,), name="Hawwel typing", daemon=True)
        self.thread.start()

    # ---- من أي thread ----

    def stop(self, restore: bool) -> None:
        self._restore = restore
        self._stopped = True
        self._wake()

    def flipped(self, result: str) -> None:
        self._flips.append(result)
        self._wake()

    def _wake(self) -> None:
        try:
            self._wake_in.send(b"x")
        except OSError:
            pass

    # ---- الـ thread ----

    def _run(self, previous: threading.Thread | None) -> None:
        if previous:
            previous.join()  # اتقفلت واتفتحت بسرعة: نستنى القديم يخلّص، علشان ما يقفلش الخدمة علينا
        shared()  # القوايم والقاموس بياخدوا وقت أول مرة: نحمّلهم دلوقتي مش وانت بتكتب
        SPELLER.check("hello", "en")
        SPELLER.check("مرحبا", "ar")
        failures = 0
        while not self._stopped:
            try:
                from .atspi import Desktop
                desktop = Desktop()
            except Exception as e:  # noqa: BLE001 — مكتبة ناقصة، أو الخدمة مش متسطّبة، أو مفيش D-Bus
                if failures == 0:
                    print("Hawwel: automatic conversion unavailable:", repr(e))
                    self._report(UNAVAILABLE)
                failures += 1
                self._pause(min(5 * failures, 60))
                continue
            failures = 0
            self._turned_on = self._turned_on or desktop.turned_on
            self._report(ON, desktop.turned_on)
            try:
                self._follow(desktop)
            except Exception as e:  # noqa: BLE001 — الاتصال اتقطع: نوصّل من الأول
                print("Hawwel: accessibility connection lost:", e)
                self._tracker.reset(keep_context=False)
                self._pause(1)
            finally:
                desktop.close()
        self._wake_in.close()
        self._wake_out.close()
        if self._restore and self._turned_on:
            from .atspi import turn_off
            turn_off()

    def _follow(self, desktop) -> None:
        follower = Follower(desktop, self._tracker, self._converted)
        while not self._stopped:
            while self._flips:
                if self._tracker.manual_flip(self._flips.popleft()):
                    learned_words.save(self._tracker.ignored)
            event = desktop.next_event()
            if event:
                follower.on_event(event)
            else:
                select.select([desktop.fileno(), self._wake_out], [], [])
                self._drain()

    def _pause(self, seconds: float) -> None:
        if not self._stopped:
            select.select([self._wake_out], [], [], seconds)
            self._drain()

    def _drain(self) -> None:
        try:
            self._wake_out.recv(1024)
        except BlockingIOError:
            pass

    def _report(self, state: str, turned_on: bool = False) -> None:
        if not self._stopped:
            self._on_state(state, turned_on)

    def _converted(self, change: Change, app: App) -> None:
        if not self._stopped:
            self._on_convert(change, app)
