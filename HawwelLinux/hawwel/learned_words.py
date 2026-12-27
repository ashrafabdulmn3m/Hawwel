"""
الكلمات اللي المستخدم تراجع عن تحويلها، علشان التحويل التلقائي ما يحوّلهاش تاني.
على الجهاز بس (~/.config/hawwel/learned-words.json).
"""

from __future__ import annotations

import json

from .paths import config_dir

_NAME = "learned-words.json"


def load() -> list[str]:
    try:
        words = json.loads((config_dir() / _NAME).read_text(encoding="utf-8"))
        return [w for w in words if isinstance(w, str)] if isinstance(words, list) else []
    except (OSError, ValueError):
        return []  # أول مرة أو ملف تالف


def save(words: list[str]) -> None:
    try:
        (config_dir() / _NAME).write_text(json.dumps(words, ensure_ascii=False), encoding="utf-8")
    except OSError:
        pass
