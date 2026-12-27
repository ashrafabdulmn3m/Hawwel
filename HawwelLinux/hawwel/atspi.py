"""
خدمة الـ accessibility بتاعة لينكس (AT-SPI2)، اللي قارئ الشاشة بيستخدمها: بتقول إيه اللي اتكتب في الخانة، وبتسمح
نغيّره في مكانه. بتشتغل على X11 وWayland، ومن غير ما نسمع الكيبورد نفسه خالص.

هنا الكلام مع D-Bus بس، وقرار التحويل في auto_convert.py. كل اتصال بيتستخدم من thread واحد.
"""

from __future__ import annotations

import os
import subprocess
import time
from collections import deque
from typing import Callable

from jeepney import (DBusAddress, HeaderFields, MatchRule, Message, MessageType, Properties, message_bus,
                     new_method_call)
from jeepney.io.blocking import open_dbus_connection

from .field_rules import App, Field, Snapshot, TextEvent

_ACCESSIBLE = "org.a11y.atspi.Accessible"
_APPLICATION = "org.a11y.atspi.Application"
_TEXT = "org.a11y.atspi.Text"
_EDITABLE = "org.a11y.atspi.EditableText"
_EVENTS = "org.a11y.atspi.Event.Object"
_REGISTRY = DBusAddress("/org/a11y/atspi/registry", "org.a11y.atspi.Registry", "org.a11y.atspi.Registry")
_LAUNCHER = DBusAddress("/org/a11y/bus", "org.a11y.Bus", "org.a11y.Bus")
_STATUS = Properties(_LAUNCHER.with_interface("org.a11y.Status"))


class _Link:
    """اتصال بـ D-Bus. لو الاتصال نفسه اتقطع بيرمي OSError."""

    def __init__(self, bus: str, on_other: Callable[[Message], None] = lambda msg: None):
        self.conn = open_dbus_connection(bus)
        self._on_other = on_other  # أي رسالة وصلت مش رد على سؤالنا

    def __enter__(self) -> "_Link":
        return self

    def __exit__(self, *_) -> None:
        self.conn.close()

    def calls(self, messages: list[Message], timeout: float = 0.4) -> list:
        """بيبعت كل الطلبات مرة واحدة ويستنى الردود. None مكان أي طلب اترفض أو اتأخر."""
        waiting = {}
        for i, message in enumerate(messages):
            serial = next(self.conn.outgoing_serial)
            waiting[serial] = i
            self.conn.send(message, serial=serial)
        results: list = [None] * len(messages)
        deadline = time.monotonic() + timeout
        while waiting:
            try:
                msg = self.conn.receive(timeout=max(0.0, deadline - time.monotonic()))
            except TimeoutError:
                break
            i = waiting.pop(msg.header.fields.get(HeaderFields.reply_serial), None)
            if i is None:
                self._on_other(msg)
            elif msg.header.message_type is MessageType.method_return:
                results[i] = msg.body
        return results


class Desktop:
    """بيوصّل بالخدمة ويطلب منها أحداث الكتابة. أي مشكلة في التوصيل بترمي استثناء."""

    def __init__(self) -> None:
        self._events: deque[TextEvent] = deque()
        with _Link("SESSION") as session:
            address, enabled = session.calls([new_method_call(_LAUNCHER, "GetAddress"), _STATUS.get("IsEnabled")], timeout=5)
            if not address or not address[0]:
                raise OSError("no accessibility bus")
            # كانت مقفولة قبل ما نوصّل: يبقى إحنا اللي بنشغّلها
            self.turned_on = _value(enabled) is False
            self._link = _Link(address[0], self._keep)
            try:
                rule = MatchRule(type="signal", interface=_EVENTS, member="TextChanged")
                ok = self._link.calls([message_bus.AddMatch(rule),
                                       new_method_call(_REGISTRY, "RegisterEvent", "s", ("object:text-changed",))], timeout=5)
                if None in ok:
                    raise OSError("the accessibility service refused")
                # النسخ الجديدة من الخدمة بتشغّل نفسها لما نطلب الأحداث، والقديمة لازم نشغّلها
                session.calls([_STATUS.set("IsEnabled", "b", True)], timeout=2)
            except BaseException:
                self.close()
                raise

    def close(self) -> None:
        self._link.conn.close()

    def fileno(self) -> int:
        return self._link.conn.sock.fileno()

    # ---- الأحداث ----

    def next_event(self) -> TextEvent | None:
        """أول حدث وصل. None لو مفيش دلوقتي."""
        while not self._events:
            try:
                self._keep(self._link.conn.receive(timeout=0))
            except TimeoutError:
                return None
        return self._events.popleft()

    def drop_events(self, source: tuple) -> None:
        """بينسى الأحداث اللي وصلت من الخانة دي ولسه ما اتقرتش"""
        self._events = deque(e for e in self._events if e.source != source)

    def _keep(self, msg: Message) -> None:
        fields = msg.header.fields
        if msg.header.message_type is MessageType.signal and fields.get(HeaderFields.member) == "TextChanged":
            event = parse_event((fields.get(HeaderFields.sender), fields.get(HeaderFields.path)), msg.body)
            if event:
                self._events.append(event)

    # ---- الأسئلة (None لو البرنامج ما ردّش) ----

    def app(self, source: tuple) -> App:
        found, pid = self._link.calls([_ask(source, _ACCESSIBLE, "GetApplication"),
                                       message_bus.GetConnectionUnixProcessID(source[0])])
        pid = pid[0] if pid else None
        name = toolkit = None
        if found:
            name, toolkit = self._link.calls([_get(found[0], _ACCESSIBLE, "Name"), _get(found[0], _APPLICATION, "ToolkitName")])
        names = [_value(name), *_process_names(pid)]
        return App(tuple(n for n in names if n), _value(toolkit) or "", pid)

    def field(self, source: tuple) -> Field | None:
        role, states, interfaces, name = self._link.calls([
            _ask(source, _ACCESSIBLE, "GetRole"), _ask(source, _ACCESSIBLE, "GetState"),
            _ask(source, _ACCESSIBLE, "GetInterfaces"), _get(source, _ACCESSIBLE, "Name")])
        if role is None or states is None or interfaces is None:
            return None
        return Field(role[0], _bits(states), tuple(interfaces[0]), _value(name) or "")

    def snapshot(self, source: tuple) -> Snapshot | None:
        role, states, count, caret = self._link.calls([
            _ask(source, _ACCESSIBLE, "GetRole"), _ask(source, _ACCESSIBLE, "GetState"),
            _get(source, _TEXT, "CharacterCount"), _get(source, _TEXT, "CaretOffset")])
        if role is None or states is None or count is None or caret is None:
            return None
        return Snapshot(role[0], _bits(states), _value(count), _value(caret))

    def states(self, source: tuple) -> int | None:
        states, = self._link.calls([_ask(source, _ACCESSIBLE, "GetState")])
        return None if states is None else _bits(states)

    def parent(self, source: tuple) -> tuple | None:
        parent, = self._link.calls([_get(source, _ACCESSIBLE, "Parent")])
        found = _value(parent)
        return tuple(found) if found and found[0] and not found[1].endswith("/null") else None

    def text(self, source: tuple, start: int, end: int) -> str | None:
        text, = self._link.calls([_ask(source, _TEXT, "GetText", "ii", (start, end))])
        return None if text is None else text[0]

    # ---- التعديل ----

    def replace(self, source: tuple, start: int, length: int, new: str, toolkit: str, caret: int | None) -> None:
        """
        بيبدّل كلام في مكانه من غير أي زراير. الطلبات بتتبعت ورا بعض علشان مفيش حاجة تدخل بينهم.
        caret: مكان المؤشر الجديد، للبرامج اللي بتحرّكه مع التعديل.
        """
        messages = [_ask(source, _EDITABLE, "DeleteText", "ii", (start, start + length)), _insert(source, start, new, toolkit)]
        if caret is not None:
            messages.append(_ask(source, _TEXT, "SetCaretOffset", "i", (caret,)))
        self._link.calls(messages)

    def insert(self, source: tuple, start: int, text: str, toolkit: str) -> None:
        self._link.calls([_insert(source, start, text, toolkit)])

    def set_caret(self, source: tuple, offset: int) -> None:
        self._link.calls([_ask(source, _TEXT, "SetCaretOffset", "i", (offset,))])


def parse_event(source: tuple, body: tuple) -> TextEvent | None:
    """body زي ما بتوصل: ("insert"، مكانها، طولها، ("s"، الكلام)، …)"""
    if not all(source) or len(body) < 4:
        return None
    detail, start, length, variant = body[:4]
    # "insert/system": الموقع أو البرنامج هو اللي كتب، مش المستخدم
    if detail not in ("insert", "delete"):
        return None
    text = variant[1] if isinstance(variant, tuple) and isinstance(variant[1], str) else ""
    return TextEvent(source, detail == "insert", start, text, length)


def turn_off() -> None:
    """بيرجّع الخدمة مقفولة زي ما كانت قبل ما نشغّلها، إلا لو قارئ الشاشة بيستخدمها."""
    try:
        with _Link("SESSION") as session:
            reader, = session.calls([_STATUS.get("ScreenReaderEnabled")], timeout=2)
            if _value(reader):
                return
            session.calls([_STATUS.set("IsEnabled", "b", False)], timeout=2)
        # النسخ الجديدة من الخدمة بتقفل نفسها، بس بتسيب إعداد GNOME شغّال
        subprocess.run(["gsettings", "set", "org.gnome.desktop.interface", "toolkit-accessibility", "false"],
                       capture_output=True, timeout=3)
    except Exception as e:  # noqa: BLE001 — مش متسطّبة أصلاً، أو مفيش D-Bus
        print("Hawwel: couldn't turn accessibility off:", e)


# ---- رسايل D-Bus ----

def _ask(source: tuple, interface: str, method: str, signature: str | None = None, body: tuple = ()) -> Message:
    return new_method_call(DBusAddress(source[1], source[0], interface), method, signature, body)


def _get(source: tuple, interface: str, name: str) -> Message:
    return Properties(DBusAddress(source[1], source[0], interface)).get(name)


def _insert(source: tuple, start: int, text: str, toolkit: str) -> Message:
    # الطول: Qt بيعد بالحروف، والباقي بيعد بالـ bytes
    length = len(text) if toolkit.lower() == "qt" else len(text.encode())
    return _ask(source, _EDITABLE, "InsertText", "isi", (start, text, length))


def _value(reply: tuple | None):
    """قيمة property: الرد بييجي (("s", "gedit"),)"""
    return reply[0][1] if reply else None


def _bits(reply: tuple) -> int:
    low, high = (list(reply[0]) + [0, 0])[:2]
    return low | high << 32


def _process_names(pid: int | None) -> list[str]:
    names = []
    if pid:
        try:
            with open(f"/proc/{pid}/comm", encoding="utf-8", errors="replace") as f:
                names.append(f.read().strip())
        except OSError:
            pass
        try:
            names.append(os.path.basename(os.readlink(f"/proc/{pid}/exe")).removesuffix(" (deleted)"))
        except OSError:
            pass
    return [n for n in names if n not in ("xdg-dbus-proxy", "bwrap")]  # الوسيط بتاع Flatpak، مش البرنامج نفسه
