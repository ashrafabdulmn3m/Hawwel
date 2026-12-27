"""
الاختصارات في لينكس بتتعمل من إعدادات الديسكتوب (ده الطريق الوحيد اللي بيشتغل على Wayland كمان):
الاختصار بيشغّل "hawwel --convert" (أو "hawwel --fix")، وده بيبلّغ البرنامج الشغّال يحوّل.

على GNOME / Ubuntu بنظبطه لوحدنا من gsettings. على باقي الديسكتوبات بنوري المستخدم الأمر يضيفه بنفسه.
"""

from __future__ import annotations

import ast
import os
import re
import shutil
import subprocess
import sys
from typing import NamedTuple

from . import system

_SCHEMA = "org.gnome.settings-daemon.plugins.media-keys"
_BASE = "/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/"

FLIP, FIX_MIXED = "convert", "fix"  # كل ميزة ليها اختصار خاص بيها


class _Entry(NamedTuple):
    path: str
    name: str
    flag: str


_ENTRIES = {
    FLIP: _Entry(_BASE + "hawwel/", "Hawwel", "--convert"),
    FIX_MIXED: _Entry(_BASE + "hawwel-fix/", "Hawwel: fix mixed text", "--fix"),
}


def _item(path: str) -> str:
    return f"{_SCHEMA}.custom-keybinding:{path}"


def command(which: str = FLIP) -> str:
    """الأمر اللي الاختصار بيشغّله"""
    flag = _ENTRIES[which].flag
    exe = shutil.which("hawwel")
    if exe:
        return f"{exe} {flag}"
    # شغّال من الكود نفسه (مش متسطّب)
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    return f"sh -c 'cd \"{root}\" && \"{sys.executable}\" -m hawwel {flag}'"


def app_command() -> str:
    """أمر فتح البرنامج (للتشغيل مع الجهاز)"""
    exe = shutil.which("hawwel")
    if exe:
        return exe
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    return f"sh -c 'cd \"{root}\" && \"{sys.executable}\" -m hawwel'"


# ---- عرض الاختصار ----

_NAMES = {"Primary": "Ctrl", "Control": "Ctrl", "Ctrl": "Ctrl", "Alt": "Alt", "Shift": "Shift",
          "Super": "Super", "Meta": "Super"}


def parts(accel: str) -> list[str]:
    """"<Primary><Alt>k" → ["Ctrl", "Alt", "K"]"""
    mods = [_NAMES.get(m, m) for m in re.findall(r"<(\w+)>", accel)]
    key = re.sub(r"<\w+>", "", accel)
    key = {"space": "Space", "Return": "Enter"}.get(key, key.upper() if len(key) == 1 else key)
    order = ["Ctrl", "Alt", "Shift", "Super"]
    return sorted(set(mods), key=order.index) + ([key] if key else [])


def describe(accel: str) -> str:
    return "+".join(parts(accel))


# ---- GNOME ----

def _gs(*args: str) -> str | None:
    try:
        r = subprocess.run(["gsettings", *args], capture_output=True, timeout=3)
        return r.stdout.decode().strip() if r.returncode == 0 else None
    except (OSError, subprocess.SubprocessError):
        return None


def _gs_list(raw: str | None) -> list[str]:
    if not raw:
        return []
    raw = raw.replace("@as ", "")
    try:
        v = ast.literal_eval(raw)
        return list(v) if isinstance(v, (list, tuple)) else []
    except (ValueError, SyntaxError):
        return []


def _norm(accel: str) -> str:
    return accel.lower().replace("<control>", "<primary>").replace("<ctrl>", "<primary>")


def apply_gnome(which: str, accel: str) -> bool:
    """بيكتب الاختصار في إعدادات GNOME. بيرجع True لو نجح."""
    if not system.is_gnome_like():
        return False
    entry = _ENTRIES[which]
    paths = _gs_list(_gs("get", _SCHEMA, "custom-keybindings"))
    if entry.path not in paths:
        paths.append(entry.path)
        if _gs("set", _SCHEMA, "custom-keybindings", str(paths)) is None:
            return False
    return all(_gs("set", _item(entry.path), k, v) is not None for k, v in
               (("name", entry.name), ("command", command(which)), ("binding", accel)))


def remove_gnome(which: str) -> None:
    """الميزة اتقفلت: الاختصار بتاعها يفضى لبرامج تانية"""
    if not system.is_gnome_like():
        return
    path = _ENTRIES[which].path
    paths = _gs_list(_gs("get", _SCHEMA, "custom-keybindings"))
    if path in paths:
        paths.remove(path)
        _gs("set", _SCHEMA, "custom-keybindings", str(paths) if paths else "@as []")
        _gs("reset-recursively", _item(path))


def gnome_is_applied(which: str, accel: str) -> bool:
    if not system.is_gnome_like():
        return False
    path = _ENTRIES[which].path
    return (_gs("get", _item(path), "binding") or "").strip("'") == accel and \
        path in _gs_list(_gs("get", _SCHEMA, "custom-keybindings"))


def conflicts(accel: str, other: str) -> bool:
    """الاختصار مستخدم في حاجة تانية؟ other: الاختصار التاني بتاع Hawwel."""
    norm = _norm(accel)
    if norm == _norm(other):
        return True
    if not system.is_gnome_like():
        return False
    for schema in ("org.gnome.desktop.wm.keybindings", "org.gnome.shell.keybindings", _SCHEMA,
                   "org.gnome.mutter.keybindings", "org.gnome.mutter.wayland.keybindings"):
        out = _gs("list-recursively", schema) or ""
        for line in out.splitlines():
            if "custom-keybinding" in line:
                continue
            if f"'{norm}'" in _norm(line.split(" ", 2)[-1]):
                return True
    # الاختصارات الخاصة التانية (مش بتاعتنا)
    ours = {e.path for e in _ENTRIES.values()}
    for p in _gs_list(_gs("get", _SCHEMA, "custom-keybindings")):
        if p not in ours and _norm((_gs("get", _item(p), "binding") or "").strip("'")) == norm:
            return True
    return False


def open_keyboard_settings() -> None:
    d = system.desktop()
    candidates = {
        "GNOME": ["gnome-control-center", "keyboard"],
        "KDE": ["systemsettings", "kcm_keys"],
        "XFCE": ["xfce4-keyboard-settings"],
        "CINNAMON": ["cinnamon-settings", "keyboard"],
        "MATE": ["mate-keybinding-properties"],
    }
    cmd = candidates.get(d)
    if cmd and shutil.which(cmd[0]):
        subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
