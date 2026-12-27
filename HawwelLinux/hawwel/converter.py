"""
تحويل الكلام بين كيبورد US والكيبورد العربي (Arabic 101 / كيبورد "ara" في لينكس).

على الماك والويندوز الجدول بيتبني من الكيبورد المتسطّب، لكن في لينكس كل ديسكتوب
بيتعامل مع الكيبوردات بطريقة مختلفة، فالجدول هنا ثابت ومطابق لكيبورد Arabic (101).
"""

from __future__ import annotations

import unicodedata

from .letters import EN, SpellCheck, elements, split_spaces

LAM_ALEF = "لا"

# (إنجليزي, عربي) — من غير Shift
_PLAIN = list(zip(
    "`qwertyuiop[]asdfghjkl;'zxcvnm,./",
    "ذضصثقفغعهخحجدشسيبلاتنمكطئءؤرىةوزظ",
)) + [("b", LAM_ALEF)]

# (إنجليزي, عربي) — مع Shift
_SHIFT = [
    ("~", "ّ"), ("Q", "َ"), ("W", "ً"), ("E", "ُ"), ("R", "ٌ"), ("T", "لإ"), ("Y", "إ"),
    ("U", "‘"), ("I", "÷"), ("O", "×"), ("P", "؛"), ("{", "<"), ("}", ">"),
    ("A", "ِ"), ("S", "ٍ"), ("D", "]"), ("F", "["), ("G", "لأ"), ("H", "أ"), ("J", "ـ"),
    ("K", "،"), ("L", "/"), ("Z", "~"), ("X", "ْ"), ("C", "}"), ("V", "{"), ("B", "لآ"),
    ("N", "آ"), ("M", "’"), ("?", "؟"),
]

# كيبورد "ara" في لينكس بيكتب ` و ' مكان ‘ و ’ بتوع ويندوز: بنفهم الاتنين
_AR_ALSO = [("U", "`"), ("M", "'")]


def is_to_arabic(text: str) -> bool:
    """النص هيتحوّل لعربي؟ (لو أغلب حروفه لاتيني)"""
    text = normalize(text)
    latin = sum(1 for c in text if c.isascii() and c.isalpha())
    arabic = sum(1 for c in text if "\u0600" <= c <= "\u06ff")
    return latin > arabic


def _is_bidi_mark(c: str) -> bool:
    """علامات الاتجاه المخفية (LRM/RLM/LRE…/LRI…) ملهاش لازمة في التحويل"""
    return "\u200e" <= c <= "\u200f" or "\u202a" <= c <= "\u202e" or "\u2066" <= c <= "\u2069"


def _is_presentation_form(c: str) -> bool:
    return "\ufb50" <= c <= "\ufdff" or "\ufe70" <= c <= "\ufeff"


def normalize(text: str) -> str:
    """
    زرار B في كيبورد لينكس ممكن يكتب "ﻻ" كحرف واحد متشكّل بدل "ل" و"ا"، وبعض البرامج بتنسخ العربي كله بالشكل ده.
    بنرجّعها للحروف العادية، ونشيل علامات الاتجاه المخفية.
    """
    if not any(_is_bidi_mark(c) or _is_presentation_form(c) for c in text):
        return text
    out = []
    for e in elements(text):
        if all(_is_bidi_mark(c) for c in e):
            continue
        out.append(unicodedata.normalize("NFKC", e) if any(_is_presentation_form(c) for c in e) else e)
    return "".join(out)


def _fix_caps(text: str, caps_lock: bool) -> str:
    """
    Caps Lock شغّال: كل حرف لاتيني ظاهر بعكس الـ Shift الحقيقي، فنقلب حالته.
    مش عارفين حالته بس كل الحروف كبيرة: غالباً كان شغّال، فنصغّرها.
    """
    if caps_lock:
        return "".join(c.swapcase() if c.isascii() else c for c in text)
    letters = [c for c in text if c.isascii() and c.isalpha()]
    if len(letters) >= 2 and all(c.isupper() for c in letters):
        return "".join(c.lower() if c.isascii() else c for c in text)
    return text


def _map(text: str, table: dict[str, str]) -> str:
    out = []
    i = 0
    while i < len(text):
        two = text[i:i + 2]
        if len(two) == 2 and two in table:  # "لا" و"لأ" و"لإ" و"لآ"
            out.append(table[two])
            i += 2
            continue
        out.append(table.get(text[i], text[i]))
        i += 1
    return "".join(out)


class LayoutConverter:
    def __init__(self, keys: list[tuple[str, str]], also: list[tuple[str, str]] = (), spell: SpellCheck | None = None):
        """keys: كل زرار بيكتب إيه على الكيبورد الإنجليزي وإيه على العربي. also: حروف عربي تانية لنفس الزراير."""
        self.en_to_ar: dict[str, str] = {}
        self.ar_to_en: dict[str, str] = {}
        for en, ar in keys:
            self.en_to_ar[en] = ar
            self.ar_to_en.setdefault(ar, en)  # لو حرف عربي جاي من مفتاحين، نفضّل اللي من غير Shift
        for en, ar in also:
            self.ar_to_en.setdefault(ar, en)
        # قاموس الجهاز، علشان نختار بين ribt و right. من غيره بنعتمد على LanguageModel لوحده
        self.spell: SpellCheck = spell or (lambda word, lang: None)

    def convert(self, text: str, caps_lock: bool = False) -> str:
        """يحوّل النص تلقائياً حسب الاتجاه."""
        text = normalize(text)
        if is_to_arabic(text):
            return _map(_fix_caps(text, caps_lock), self.en_to_ar)
        return "".join(self._best_english(t) if is_word else t for t, is_word in split_spaces(text))

    def to_english(self, text: str) -> str:
        """تحويل في اتجاه محدد: الحروف اللي بلغة تانية بتفضل زي ما هي ("اello" ← "hello")"""
        return _map(normalize(text), self.ar_to_en)

    def to_arabic(self, text: str) -> str:
        return _map(normalize(text), self.en_to_ar)

    def english_options(self, word: str) -> list[str]:
        """
        زرار B بيكتب "لا"، وكمان G وبعده H بيكتبوا "لا": فـ "قهلاف" ممكن تكون ribt أو right.
        بنرجّع كل الاحتمالات (لحد 3 مرات في الكلمة).
        """
        word = normalize(word)
        pieces = word.split(LAM_ALEF)
        if self.ar_to_en.get(LAM_ALEF) != "b" or not 2 <= len(pieces) <= 4:
            return [_map(word, self.ar_to_en)]
        options = [_map(pieces[0], self.ar_to_en)]
        for piece in pieces[1:]:
            rest = _map(piece, self.ar_to_en)
            options = [o + key + rest for o in options for key in ("b", "gh")]
        return options

    def _best_english(self, word: str) -> str:
        options = self.english_options(word)
        if len(options) == 1:
            return options[0]
        from .language_model import shared  # بيتحمّل لو احتجناه بس
        best, best_score = options[0], float("-inf")
        for option in options:
            core = _trim_punctuation(option)
            score = shared().score(core, EN, self.spell(core.lower(), EN) if core else None)
            if score > best_score:
                best, best_score = option, score
        return best


def _trim_punctuation(s: str) -> str:
    start, end = 0, len(s)
    while start < end and unicodedata.category(s[start]).startswith("P"):
        start += 1
    while end > start and unicodedata.category(s[end - 1]).startswith("P"):
        end -= 1
    return s[start:end]


CONVERTER = LayoutConverter(_PLAIN + _SHIFT, _AR_ALSO)


def convert(text: str) -> str:
    return CONVERTER.convert(text)
