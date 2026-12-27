"""أدوات صغيرة للنصوص (نفس Core/Letters.cs في نسخة ويندوز)."""

from __future__ import annotations

import unicodedata
from typing import Callable, Optional

AR, EN = "ar", "en"

# رأي القاموس في الكلمة: True صح، False غلط، None = مفيش قاموس للغة دي
SpellCheck = Callable[[str, str], Optional[bool]]


def other(lang: str) -> str:
    return EN if lang == AR else AR


def elements(s: str) -> list[str]:
    """الحروف زي ما الإنسان بيشوفها: "جّ" حرف واحد (ج وعليها شدّة)."""
    out: list[str] = []
    for ch in s:
        if out and ord(ch) >= 0x0300 and (unicodedata.category(ch) in ("Mn", "Me", "Mc") or ch == "\u200d"):
            out[-1] += ch
        else:
            out.append(ch)
    return out


def is_ascii_letter(c: str) -> bool:
    return len(c) == 1 and c.isascii() and c.isalpha()


def is_upper(c: str) -> bool:
    return c != "" and c[0].isupper()


def is_lower(c: str) -> bool:
    return c != "" and c[0].islower()


def is_letter(c: str) -> bool:
    """حرف في أي لغة (والتشكيل العربي لوحده بيتحسب حرف)"""
    return c != "" and (c[0].isalpha() or "\u064b" <= c[0] <= "\u0657")


def is_arabic_letter(c: str) -> bool:
    """الحروف والتشكيل (الفواصل العربي ، ؛ ؟ مش حروف)"""
    return "\u0621" <= c <= "\u0652" or "\u066e" <= c <= "\u06d3"


def split_spaces(text: str) -> list[tuple[str, bool]]:
    """الكلمات والمسافات بالترتيب (كل مسافة لوحدها): (النص، هل هو كلمة)"""
    out: list[tuple[str, bool]] = []
    start = 0
    for i in range(len(text) + 1):
        if i < len(text) and not text[i].isspace():
            continue
        if i > start:
            out.append((text[start:i], True))
        if i < len(text):
            out.append((text[i], False))
        start = i + 1
    return out
