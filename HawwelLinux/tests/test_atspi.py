"""
الكلام الحقيقي مع D-Bus: باص صغير هنا بيمثّل دور النظام وبرنامج فيه خانة كتابة، والرسايل بتمشي بنفس البروتوكول.
محتاج jeepney (من requirements.txt)، ومن غيرها الاختبارات دي بتتفوّت.
"""

import os
import socket
import tempfile
import threading
import time
import unittest
from unittest import mock

import harness  # noqa: F401 — بيظبط مكان hawwel

try:
    from jeepney import HeaderFields, MessageType, Parser, DBusAddress, new_error, new_method_return, new_signal
except ImportError:
    raise unittest.SkipTest("jeepney is not installed")

if hasattr(socket, "SCM_CREDS"):
    del socket.SCM_CREDS  # jeepney على الماك بتوصّل بطريقة الماك بيرفضها، فبنخليها تستخدم طريقة لينكس

from hawwel import atspi, auto_convert
from hawwel.field_rules import STATE_EDITABLE, STATE_FOCUSED

APP, ROOT, FIELD = ":1.7", "/org/a11y/atspi/accessible/root", "/org/a11y/atspi/accessible/5"
TEXT = "org.a11y.atspi.Text"


class Bus:
    """باص + خدمة الـ accessibility + برنامج، كلهم في thread واحد"""

    def __init__(self, folder: str, toolkit: str = "GTK"):
        self.address = "unix:path=" + os.path.join(folder, "bus")
        self.enabled = self.screen_reader = False
        self.registered, self.rules, self.seen = [], [], []
        self.toolkit, self.text, self.caret = toolkit, "", 0
        self.deaf = False  # البرنامج معلّق ومش بيرد
        self._clients, self._serial = [], 100
        self._lock = threading.Lock()
        self._server = socket.socket(socket.AF_UNIX)
        self._server.bind(self.address.split("=")[1])
        self._server.listen()
        threading.Thread(target=self._accept, daemon=True).start()

    def close(self):
        self._server.close()
        self.drop_clients()

    def drop_clients(self):
        for sock in list(self._clients):
            try:
                sock.shutdown(socket.SHUT_RDWR)  # الـ thread بتاعه هيقفله
            except OSError:
                pass
        self._clients.clear()

    def _accept(self):
        while True:
            try:
                sock, _ = self._server.accept()
            except OSError:
                return
            threading.Thread(target=self._client, args=(sock,), daemon=True).start()

    def _client(self, sock):
        with sock:
            self._serve(sock)
            if sock in self._clients:
                self._clients.remove(sock)

    def _serve(self, sock):
        data = b""
        while b"BEGIN\r\n" not in data:
            part = sock.recv(1024)
            if not part:
                return
            data += part
            if b"AUTH" in data and data.endswith(b"\r\n") and b"BEGIN" not in data:
                sock.sendall(b"OK 0123456789abcdef0123456789abcdef\r\n")
                data = b""
        self._clients.append(sock)
        parser = Parser()
        parser.add_data(data.split(b"BEGIN\r\n", 1)[1])
        while True:
            message = parser.get_next_message()
            if message is None:
                try:
                    part = sock.recv(4096)
                except OSError:
                    return
                if not part:
                    return
                parser.add_data(part)
                continue
            self._answer(sock, message)

    def _send(self, sock, message, sender="org.freedesktop.DBus"):
        with self._lock:
            self._serial += 1
            message.header.fields[HeaderFields.sender] = sender
            try:
                sock.sendall(message.serialise(serial=self._serial))
            except OSError:
                pass  # الطرف التاني قفل

    def _answer(self, sock, message):
        fields = message.header.fields
        member, path, target = (fields.get(f) for f in (HeaderFields.member, HeaderFields.path, HeaderFields.destination))
        if target == APP and self.deaf:
            return
        self.seen.append((member, path, message.body))
        try:
            signature, body = self._reply(member, path, message.body)
            self._send(sock, new_method_return(message, signature, body), target)
        except KeyError:
            self._send(sock, new_error(message, "org.freedesktop.DBus.Error.UnknownMethod"), target)

    def _reply(self, member, path, body):
        if member == "Get":
            kind, value = {
                "IsEnabled": ("b", self.enabled), "ScreenReaderEnabled": ("b", self.screen_reader),
                "Name": ("s", "gedit" if path == ROOT else ""), "ToolkitName": ("s", self.toolkit),
                "CharacterCount": ("i", len(self.text)), "CaretOffset": ("i", self.caret),
                "Parent": ("(so)", (APP, ROOT)),
            }[body[1]]
            return "v", ((kind, value),)
        if member == "Set":
            self.enabled = body[2][1]
            return None, ()
        if member == "RegisterEvent":
            self.registered.append(body[0])
            return None, ()
        if member == "AddMatch":
            self.rules.append(body[0])
            return None, ()
        if member == "DeleteText":
            self.edit(body[0], body[1], "")
            return "b", (True,)
        if member == "InsertText":
            position, text, length = body
            # Qt بيقص الكلام على الطول ده بالحروف، والباقي بالـ bytes: لو الطول غلط الكلام هيطلع ناقص
            text = text[:length] if self.toolkit == "Qt" else text.encode()[:length].decode()
            self.edit(position, position, text)
            return "b", (True,)
        if member == "SetCaretOffset":
            self.caret = body[0]
            return "b", (True,)
        return {
            "Hello": lambda: ("s", (":1.99",)),
            "GetAddress": lambda: ("s", (self.address,)),
            "GetConnectionUnixProcessID": lambda: ("u", (2 ** 22 + 1,)),
            "GetRole": lambda: ("u", (79,)),
            "GetState": lambda: ("au", ([1 << STATE_EDITABLE | 1 << STATE_FOCUSED, 0],)),
            "GetInterfaces": lambda: ("as", ([TEXT, "org.a11y.atspi.EditableText"],)),
            "GetApplication": lambda: ("(so)", ((APP, ROOT),)),
            "GetText": lambda: ("s", (self.text[body[0]:body[1]],)),
        }[member]()

    # ---- البرنامج ----

    def edit(self, start, end, new):
        old = self.text[start:end]
        self.text = self.text[:start] + new + self.text[end:]
        if self.caret >= end:
            self.caret += len(new) - len(old)
        for detail, text in (("delete", old), ("insert", new)):
            if text:
                self.emit(detail, start, text)

    def emit(self, detail, start, text):
        emitter = DBusAddress(FIELD, interface="org.a11y.atspi.Event.Object")
        for sock in list(self._clients):
            signal = new_signal(emitter, "TextChanged", "siiva{sv}", (detail, start, len(text), ("s", text), {}))
            self._send(sock, signal, APP)

    def type(self, keys):
        for key in keys:
            self.edit(self.caret, self.caret, key)
            time.sleep(0.02)


def wait_for(condition, seconds=3.0):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        if condition():
            return True
        time.sleep(0.01)
    return False


class BusTests(unittest.TestCase):
    toolkit = "GTK"

    def setUp(self):
        quiet = mock.patch("builtins.print")  # رسايل "الخدمة مش موجودة" متوقّعة هنا
        quiet.start()
        self.addCleanup(quiet.stop)
        folder = tempfile.TemporaryDirectory(dir="/tmp")  # المسار لازم يبقى قصير (حد الـ unix socket)
        self.addCleanup(folder.cleanup)
        self.bus = Bus(folder.name, self.toolkit)
        self.addCleanup(self.bus.close)
        self._env("DBUS_SESSION_BUS_ADDRESS", self.bus.address)
        self._env("XDG_CONFIG_HOME", folder.name)
        self.folder = folder.name

    def _env(self, name, value):
        old = os.environ.get(name)
        os.environ[name] = value
        self.addCleanup(lambda: os.environ.pop(name) if old is None else os.environ.__setitem__(name, old))


class DesktopTests(BusTests):
    def setUp(self):
        super().setUp()
        self.desktop = atspi.Desktop()
        self.addCleanup(self.desktop.close)
        self.source = (APP, FIELD)

    def test_connecting(self):
        self.assertEqual(self.bus.registered, ["object:text-changed"])
        self.assertIn("TextChanged", self.bus.rules[0])
        self.assertTrue(self.bus.enabled)
        self.assertTrue(self.desktop.turned_on)
        again = atspi.Desktop()
        self.addCleanup(again.close)
        self.assertFalse(again.turned_on)  # كانت شغّالة أصلاً: مش إحنا اللي شغّلناها

    def test_questions(self):
        self.bus.text, self.bus.caret = "مرحبا hello", 6
        d, source = self.desktop, self.source
        self.assertEqual(d.app(source)[:2], (("gedit",), "GTK"))
        self.assertEqual(d.field(source)[2:], ((TEXT, "org.a11y.atspi.EditableText"), ""))
        snapshot = d.snapshot(source)
        self.assertEqual((snapshot.role, snapshot.count, snapshot.caret), (79, 11, 6))
        self.assertEqual(d.states(source), 1 << STATE_EDITABLE | 1 << STATE_FOCUSED)
        self.assertEqual(d.parent(source), (APP, ROOT))
        self.assertEqual(d.text(source, 0, 5), "مرحبا")

    def test_events(self):
        self.bus.emit("insert", 0, "a")
        self.bus.emit("insert/system", 0, "b")  # الموقع نفسه اللي كتب
        self.bus.emit("delete", 0, "c")
        self.assertEqual(self.desktop.text(self.source, 0, 1), "")  # الأحداث اللي بتوصل وسط سؤال ما بتضيعش
        events = [self.desktop.next_event() for _ in range(3)]
        self.assertEqual([(e.inserted, e.text) for e in events[:2]], [(True, "a"), (False, "c")])
        self.assertIsNone(events[2])
        self.assertEqual(events[0].source, self.source)

    def test_app_that_does_not_answer(self):
        self.bus.deaf = True
        started = time.monotonic()
        self.assertIsNone(self.desktop.snapshot(self.source))
        self.assertLess(time.monotonic() - started, 1)

    def test_turning_off(self):
        self.bus.screen_reader = True
        atspi.turn_off()
        self.assertTrue(self.bus.enabled)  # قارئ الشاشة محتاجها
        self.bus.screen_reader = False
        atspi.turn_off()
        self.assertFalse(self.bus.enabled)

    def test_malformed_events_are_ignored(self):
        for body in ((), ("insert",), ("insert", 0, 1, 5), ("", 0, 0, ("s", "a"), {})):
            event = atspi.parse_event(self.source, body)
            self.assertTrue(event is None or event.text == "", body)


class AutoConvertTests(BusTests):
    def start(self):
        self.converted, self.states = [], []
        auto = auto_convert.AutoConvert(lambda change, app: self.converted.append((change.new, app.names)),
                                        lambda state, turned_on: self.states.append((state, turned_on)))
        auto.start()
        self.addCleanup(auto.stop)
        self.assertTrue(wait_for(lambda: self.states))
        return auto

    def test_typing_and_undo(self):
        auto = self.start()
        self.assertEqual(self.states, [(auto_convert.ON, True)])
        self.bus.type("lvpfh ")
        self.assertTrue(wait_for(lambda: self.converted), self.bus.text)
        self.assertEqual((self.bus.text, self.bus.caret), ("مرحبا ", 6))
        self.assertEqual(self.converted[0], (["مرحبا"], ("gedit",)))

        # الاختصار على طول بعدها: بيرجع زي ما كان وبيتعلّم
        auto.note_manual_flip("lvpfh ")
        path = os.path.join(self.folder, "hawwel", "learned-words.json")
        self.assertTrue(wait_for(lambda: os.path.exists(path)))
        self.bus.edit(0, 6, "")
        self.bus.type("lvpfh ")
        time.sleep(0.3)
        self.assertEqual(self.bus.text, "lvpfh ")

    def test_stopping(self):
        auto = self.start()
        auto.stop()
        time.sleep(0.2)
        self.bus.type("lvpfh ")
        time.sleep(0.2)
        self.assertEqual(self.bus.text, "lvpfh ")

    def test_reconnecting(self):
        self.start()
        self.bus.drop_clients()
        self.assertTrue(wait_for(lambda: len(self.states) == 2, 5))
        self.bus.type("lvpfh ")
        self.assertTrue(wait_for(lambda: self.bus.text == "مرحبا "), self.bus.text)

    def test_no_service(self):
        os.environ["DBUS_SESSION_BUS_ADDRESS"] = "unix:path=/nonexistent"
        self.start()
        self.assertEqual(self.states, [(auto_convert.UNAVAILABLE, False)])


class QtAutoConvertTests(AutoConvertTests):
    toolkit = "Qt"


if __name__ == "__main__":
    unittest.main()
