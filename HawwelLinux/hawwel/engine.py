"""
نفس منطق Engine.swift: ينسخ التحديد → يحوّله → يلصقه → يرجّع الـ clipboard القديم.
لو مفيش كلام محدد: بيحدد آخر كلمة قبل المؤشر ويحوّلها (لو الإعداد شغّال).
"""

from __future__ import annotations

import threading
import time
import uuid
from typing import Callable, NamedTuple

from PySide6.QtCore import QObject, Signal

from . import last_word, mixed_fix, system
from .converter import CONVERTER, is_to_arabic
from .speller import SPELLER

READY, CONVERTED, NO_SELECTION, NO_TOOLS, ERROR = "ready", "converted", "no_selection", "no_tools", "error"

FLIP = "flip"  # الكلام المحدد كله يتقلب للغة التانية
FIX_MIXED = "fix"  # الكلمات المكتوبة بالكيبورد الغلط بس هي اللي تتحوّل


class Copied(NamedTuple):
    text: str | None  # الكلام المحدد
    nothing_selected: bool  # البرنامج ما نسخش أي حاجة. لو False والكلام None يبقى المحدد مش كلام (صورة، ملف…)


class Picked(NamedTuple):
    """
    كلام إحنا اللي حددناه. before: اتحدد قبله غصب عننا وهيرجع زي ما هو.
    undo: بيشيل التحديد ويرجّع المؤشر مكانه لو طلع مفيش حاجة تتغيّر.
    """
    before: str
    text: str
    undo: Callable[[], None]


class Engine(QObject):
    # (النتيجة، هل كانت في خانة "جرّب هنا")
    finished = Signal(str, bool)

    def __init__(self, stats, settings):
        super().__init__()
        self.stats = stats
        self.settings = settings
        self.status = READY
        # المستخدم قلب كلام بالاختصار (ومعاه النتيجة): التحويل التلقائي بيتعلّم منه. بيتنادى من thread تاني.
        self.on_flip: Callable[[str], None] = lambda text: None
        self._busy = False
        self._lock = threading.Lock()
        CONVERTER.spell = SPELLER.check

    def run(self, mode: str = FLIP, practice: bool = False) -> None:
        with self._lock:
            if self._busy:
                return
            self._busy = True
        threading.Thread(target=self._work, args=(mode, practice), daemon=True).start()

    def _work(self, mode: str, practice: bool) -> None:
        result = ERROR
        try:
            result = self._convert(mode, practice)
        except Exception as e:  # noqa: BLE001 — أي مشكلة في أداة خارجية ما توقعش البرنامج
            print("Hawwel: conversion failed:", e)
            result = ERROR
        finally:
            with self._lock:
                self._busy = False
            self.status = result
            self.finished.emit(result, practice)  # بيوصل للـ main thread

    def _convert(self, mode: str, practice: bool) -> str:
        if system.missing_tools():
            return NO_TOOLS

        caps_lock = system.caps_lock_on()
        system.wait_for_release()
        app = system.active_app()
        terminal = ("shift",) if system.is_terminal(app) else ()

        saved = system.clipboard_get()

        def copy() -> Copied:
            return _copy_selection(("ctrl", *terminal, "c"))

        text, nothing_selected = copy()
        picked = None
        if nothing_selected and system.can_select_with_keys(app):
            # تصليح الكلام المخلوط بيحوّل الكلمات الغلط بس، فآمن ناخد السطر كله
            if mode == FIX_MIXED or self.settings.convert_last_word:
                picked = _select_with_keys(mode == FIX_MIXED, lambda: copy().text)
                text = picked.text if picked else None
        if not text:
            system.clipboard_set(saved or "")
            return NO_SELECTION

        if mode == FIX_MIXED:
            fixed = mixed_fix.fix(text, CONVERTER, caps_lock)
            if fixed is None:  # كل الكلام مكتوب صح: نسيبه زي ما هو
                if picked:
                    picked.undo()
                system.clipboard_set(saved or "")
                return READY
            converted, to_arabic = fixed
        else:
            converted, to_arabic = CONVERTER.convert(text, caps_lock), is_to_arabic(text)
            # لو قلب كلمة التحويل التلقائي لسه محوّلها: يبقى مش عايزها، فيتعلّمها
            self.on_flip(converted)

        system.clipboard_set((picked.before if picked else "") + converted)
        time.sleep(0.05)
        system.press_combo("ctrl", *terminal, "v")
        time.sleep(0.35)
        system.clipboard_set(saved or "")

        if not practice:
            self.stats.record(len(text), to_arabic, system.display_name(app))
        return CONVERTED


def _copy_selection(keys: tuple[str, ...]) -> Copied:
    # علامة مؤقتة في الـ clipboard: لو فضلت زي ما هي بعد النسخ يبقى مفيش حاجة محددة
    marker = f"hawwel-{uuid.uuid4().hex}"
    system.clipboard_set(marker)
    time.sleep(0.05)
    system.press_combo(*keys)

    text = marker
    for _ in range(12):  # لحد ~0.5 ثانية
        time.sleep(0.04)
        text = system.clipboard_get()
        if text and text != marker:
            return Copied(text, False)
    return Copied(None, text == marker)


def _select_with_keys(whole_line: bool, copy: Callable[[], "str | None"]) -> Picked | None:
    """
    بيحدد آخر كلمة قبل المؤشر، أو السطر من أوله لحد المؤشر.
    السطر كمان بنبدأه بآخر كلمة: كده بنعرف المؤشر يرجع منين، وخانة الباسورد (النسخ فيها مقفول) بترجع زي ما كانت.
    """
    def arrow(left: bool) -> str:
        return "left" if left else "right"

    copied = False

    def extend(left: bool) -> str | None:
        nonlocal copied
        system.press_combo("ctrl", "shift", arrow(left))
        time.sleep(0.06)
        text = copy()
        copied = copied or text is not None
        return text

    def collapse(left: bool) -> None:
        system.press_combo(arrow(left))
        time.sleep(0.03)

    found = last_word.find_word_with_keys(extend, collapse)
    if found is None:
        if not copied:
            # خانة ما بتنسخش (باسورد مثلاً): ممكن تكون آخر حركة سابت كلام متحدد من غير ما نعرف، ولو كتبت بعدها
            # هيتمسح. المؤشر كان في آخر الخانة (العادي)، ودي بترجّعه هناك من غير تحديد، عربي أو إنجليزي.
            # مش End لوحدها: لو إحنا في صفحة موقع مش في خانة هتنزّل الصفحة لآخرها.
            system.press_combo("shift", "end")
        return None
    undo = lambda: collapse(found.collapse_left)  # noqa: E731
    if not whole_line:
        return Picked(found.before, found.word, undo)

    system.press_combo("shift", "home")
    time.sleep(0.06)
    line = copy()
    if not line or not line.endswith(found.word):
        undo()
        return None
    return Picked("", line, undo)
