"""
التحويل التلقائي بيشتغل فين وما بيشتغلش فين (من غير أي D-Bus، علشان نقدر نختبره).
القاعدة: لازم نتأكد إنها خانة كلام عادية. أي شك = ما نحوّلش.
"""

from __future__ import annotations

from typing import Collection, Iterable, NamedTuple

from .system import TERMINALS

TEXT, UNKNOWN, PASSWORD = "text", "unknown", "password"


class TextEvent(NamedTuple):
    """المستخدم كتب أو مسح كلام في خانة"""
    source: tuple  # (عنوان البرنامج، مكان الخانة جوّاه)
    inserted: bool
    start: int
    text: str
    length: int


class App(NamedTuple):
    names: tuple  # كل الأسماء اللي عرفناها، وأولهم الاسم اللي البرنامج بيعرّف نفسه بيه
    toolkit: str
    pid: int | None


class Field(NamedTuple):
    role: int
    states: int
    interfaces: tuple
    name: str


class Snapshot(NamedTuple):
    """الخانة دلوقتي: نوعها وحالتها وعدد حروفها ومكان المؤشر"""
    role: int
    states: int
    count: int
    caret: int


# أرقام أنواع العناصر وحالاتها (atspi-constants.h)
ROLE_PASSWORD = 40
_TEXT_ROLES = {
    11,  # COMBO_BOX
    32,  # LIST_ITEM (محررات الكلام في المواقع)
    56,  # TABLE_CELL
    61,  # TEXT
    73,  # PARAGRAPH
    76,  # AUTOCOMPLETE
    77,  # EDITBAR
    79,  # ENTRY
    82, 94, 95, 96,  # DOCUMENT_FRAME / TEXT / WEB / EMAIL
    83,  # HEADING
    85,  # SECTION
}
STATE_EDITABLE, STATE_FOCUSED, STATE_READ_ONLY = 7, 12, 43

# الترمينال ومحررات الكود (الكلام فيها أوامر وأسماء متغيرات)، والأجهزة البعيدة والـ virtual machines
# (الكيبورد بتاعها مش بتاعنا)، وبرامج الباسوردات وشاشات الأمان. كله بحروف صغيرة.
_EXCLUDED = TERMINALS | {
    # ترمينال
    "ghostty", "warp", "warp-terminal", "hyper", "tabby", "rio", "cool-retro-term", "deepin-terminal", "contour", "terminal",
    "console",
    # كود
    "code", "code-oss", "code-insiders", "codium", "vscodium", "visual studio code", "cursor", "windsurf", "zed", "zeditor",
    "zed-editor", "sublime_text", "sublime-text", "atom", "pulsar", "kate", "kdevelop", "gnome-builder", "builder", "geany",
    "codeblocks", "qtcreator", "eclipse", "netbeans", "java", "idea", "pycharm", "webstorm", "phpstorm", "clion", "goland",
    "rider", "rubymine", "datagrip", "rustrover", "android-studio", "studio", "gvim", "vim", "nvim", "nvim-qt", "neovide",
    "emacs", "emacs-gtk", "emacs-pgtk", "lite-xl", "notepadqq", "bluefish", "arduino", "arduino-ide", "rstudio", "spyder",
    "octave", "octave-gui", "matlab", "godot", "thonny", "idle", "lapce", "cudatext", "textadept", "scite", "dbeaver",
    # أجهزة بعيدة وvirtual machines
    "remmina", "krdc", "vinagre", "gnome-connections", "connections", "virt-viewer", "remote-viewer", "virt-manager",
    "virtualbox", "virtualboxvm", "vmware", "vmplayer", "gnome-boxes", "boxes", "teamviewer", "anydesk", "rustdesk",
    "vncviewer", "xfreerdp", "parsecd", "moonlight",
    # باسوردات وشاشات الأمان
    "keepassxc", "keepass", "keepass2", "1password", "bitwarden", "dashlane", "nordpass", "enpass", "proton-pass", "seahorse",
    "secrets", "gnome-secrets", "gcr-prompter", "ssh-askpass", "ksshaskpass", "kwalletd5", "kwalletd6", "kwalletmanager5",
    "gnome-shell", "plasmashell", "cinnamon", "gdm", "gdm-greeter", "lightdm", "sddm-greeter", "swaylock", "hyprlock",
}
_EXCLUDED_PREFIXES = ("pinentry", "polkit", "gcr4-", "kscreenlocker", "qemu-system", "jetbrains")
_SHORT = {name[:15] for name in _EXCLUDED}  # النظام بيقصّ اسم العملية عند 15 حرف

_PASSWORD_WORDS = ("passw", "passphrase", "passcode", "كلمة المرور", "كلمة السر", "كلمه السر", "الرقم السري", "باسورد", "باسوورد")


def is_excluded(names: Iterable[str]) -> bool:
    """names: كل أسماء البرنامج اللي عرفناها. مش عارفين ولا اسم = ما نحوّلش فيه."""
    known = [n.strip().lower() for n in names if n and n.strip()]
    for name in known:
        for n in (name, name.rsplit(".", 1)[-1]):  # "org.gnome.Console" ← "console"
            if n in _EXCLUDED or n in _SHORT or n.startswith(_EXCLUDED_PREFIXES):
                return True
    return not known


def classify(role: int, states: int, interfaces: Collection[str], name: str) -> str:
    """name: اسم الخانة. لو المستخدم ضغط "أظهر الباسورد" الخانة بتبقى خانة عادية، والاسم هو اللي بيقولنا."""
    if role == ROLE_PASSWORD or any(w in name.lower() for w in _PASSWORD_WORDS):
        return PASSWORD
    editable = has_state(states, STATE_EDITABLE) and not has_state(states, STATE_READ_ONLY)
    can_edit = "org.a11y.atspi.Text" in interfaces and "org.a11y.atspi.EditableText" in interfaces
    return TEXT if role in _TEXT_ROLES and editable and can_edit else UNKNOWN


def has_state(states: int, state: int) -> bool:
    return bool(states >> state & 1)
