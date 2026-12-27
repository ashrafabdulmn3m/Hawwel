"""
بيقيس الكلمة "طبيعية" قد إيه في لغة معيّنة: لوغاريتم احتمالها (رقم سالب، والأقرب للصفر أحسن).

بيجمع 4 مصادر وياخد أحسنهم (نفس LanguageModel.swift و LanguageModel.cs بالظبط):
1. ترتيب الكلمات الشائعة (words-ar.txt / words-en.txt، من الأشيع للأقل): "في" أشيع بكتير من "هس"
2. كلمة شائعة بزوايد عربي: "والمشروع" = و + ال + مشروع، "ملفاتها" = ملفات + ها
3. قاموس الجهاز لو موجود: الكلمة صح إملائياً بس مش في القايمة
4. تتابع الحروف (trigrams): "ashraf" مش في القاموس بس شكلها كلمة، و"شساقشب" لأ
"""

from __future__ import annotations

import math
import threading

from .letters import AR, EN
from .paths import DATA_DIR

_AR_PREFIXES = ["", "ال", "و", "ف", "ب", "ل", "ك", "وال", "بال", "فال", "كال", "لل", "ولل", "وب", "ول",
                "ه", "ح", "س", "م", "وم", "ي", "ت", "ن", "ا", "بي", "بت", "بن", "هي", "هت", "هن", "سي", "ست", "وي", "وت"]
_AR_SUFFIXES = ["", "ه", "ها", "هم", "ك", "كم", "نا", "ي", "ني", "ين", "ون", "ات", "ان", "وا", "و", "ش",
                "ته", "تها", "تهم", "تك", "تي", "تنا", "يه", "هاش", "لك", "له", "لي", "لنا", "يها", "ا", "ت"]
_EN_SUFFIXES = ["'s", "s", "es", "ed", "d", "ing", "er", "ers", "ly", "y", "ness", "able", "ment"]


def normalize(word: str, lang: str) -> str:
    """
    عربي: من غير تشكيل ولا تطويل، والألفات والهاء/التاء المربوطة في الآخر واحد (الناس بتكتبهم بالطريقتين).
    والحرف المتكرر للتطويل بيتقصّر: "هههههه" ← "هه"، "soooo" ← "soo"
    """
    out: list[str] = []
    for c in word.lower() if lang == EN else word:
        if lang == AR:
            if "\u064b" <= c <= "\u0652" or c == "\u0640":
                continue
            if c in "أإآٱ":
                c = "ا"
        elif c == "’":
            c = "'"
        if len(out) >= 2 and out[-1] == c and out[-2] == c:
            continue
        out.append(c)
    if lang == AR and len(out) > 1:
        out[-1] = {"ة": "ه", "ى": "ي"}.get(out[-1], out[-1])
    return "".join(out)


class _Model:
    """لغة واحدة"""

    def __init__(self, words: list[str], alphabet: str, prefixes: list[str], suffixes: list[str]):
        # لوغاريتم احتمال كل كلمة في القايمة (قانون زيف: الكلمة رقم r احتمالها حوالي 0.1/r)
        self.words: dict[str, float] = {}
        for w in words:
            if w not in self.words:
                self.words[w] = math.log(0.11 / (len(self.words) + 2.7))

        # 0 = أول/آخر الكلمة، 1 = أي حرف مش في الأبجدية
        self.index: dict[str, int] = {}
        for c in alphabet:
            self.index.setdefault(c, len(self.index) + 2)
        n = self.size = len(self.index) + 2
        c3 = [0.0] * (n * n * n)
        index = self.index

        def count(w: str, weight: float) -> None:
            a = b = 0
            for ch in w:
                c = index.get(ch, 1)
                c3[(a * n + b) * n + c] += weight
                a, b = b, c
            c3[(a * n + b) * n] += weight

        for w in self.words:
            count(w, 1)
            if len(w) < 3:
                continue
            for p in prefixes:
                count(p + w, 0.15)
            for s in suffixes:
                count(w + s, 0.15)

        # احتمال كل حرف: من حرفين قبله، ولو قليل نرجع لحرف واحد، وبعدين لتكرار الحرف نفسه
        c2 = [0.0] * (n * n)
        c1 = [0.0] * n
        for a in range(n):
            for b in range(n):
                row = (a * n + b) * n
                for c in range(n):
                    v = c3[row + c]
                    if v:
                        c2[b * n + c] += v
                        c1[c] += v
        total = sum(c1)
        # لوغاريتم احتمال كل حرف بعد الحرفين اللي قبله
        self.table = [0.0] * (n * n * n)
        for b in range(n):
            b_total = sum(c2[b * n:b * n + n])
            p2 = [(c2[b * n + c] + 4 * (c1[c] + 0.5) / (total + 0.5 * n)) / (b_total + 4) for c in range(n)]
            for a in range(n):
                row = (a * n + b) * n
                counts = c3[row:row + n]
                ab_total = sum(counts) + 3
                self.table[row:row + n] = [math.log((v + 3 * p) / ab_total) for v, p in zip(counts, p2)]

    def char_score(self, w: str) -> float:
        n, a, b, total = self.size, 0, 0, 0.0
        for ch in w:
            c = self.index.get(ch, 1)
            total += -9 if c == 1 else self.table[(a * n + b) * n + c]
            a, b = b, c
        return total + self.table[(a * n + b) * n]


class LanguageModel:
    def __init__(self, arabic: str, english: str):
        ar = arabic.split()
        # الكلمات اللي آخرها "ى" فعلاً (على، حتى). الباقي ("هى"، "فى") كتابة أقل من "هي" و"في"
        self._alef_maqsura = {normalize(w, AR) for w in ar if w.endswith("ى")}
        self._models = {
            AR: _Model([normalize(w, AR) for w in ar], "ابتثجحخدذرزسشصضطظعغفقكلمنهويةىءؤئ",
                       ["ال", "و", "ب", "ل", "وال", "ه", "م"], ["ها", "هم", "ه", "ك", "ي", "ين", "ات", "نا"]),
            EN: _Model([normalize(w, EN) for w in english.split()], "abcdefghijklmnopqrstuvwxyz'",
                       ["re", "un"], ["s", "ed", "ing", "er", "ly", "ion", "'s"]),
        }

    def is_listed(self, word: str, lang: str) -> bool:
        return normalize(word, lang) in self._models[lang].words

    def score(self, word: str, lang: str, valid: bool | None) -> float:
        """valid: رأي القاموس في الكلمة (None = مفيش قاموس، فبنكمّل من غيره)"""
        w = normalize(word, lang)
        if not w:
            return -30
        model = self._models[lang]
        chars = model.char_score(w)
        best = -5.5 + chars
        if lang == AR:
            # ة و ى بييجوا في آخر الكلمة بس. في الكلام المكتوب بالكيبورد الغلط بييجوا في أي حتة (m و n)
            best -= 5 * (w.count("ة", 0, len(w) - 1) + w.count("ى", 0, len(w) - 1))
        listed = model.words.get(w)
        if listed is not None:
            best = max(best, listed)
        affixed = self._affixed(w, lang)
        if affixed is not None:
            best = max(best, affixed)
        if valid and len(w) > 1:
            # القاموس بيقبل اختصارات وكلمات قصيرة ملهاش معنى كتير، فالقصير بناخده بحذر
            short = {2: 3.0, 3: 1.5}.get(len(w), 0.0)
            best = max(best, max(-13.5, -8.5 + 0.3 * chars) - short)
        if lang == AR and word.endswith("ى") and w not in self._alef_maqsura:
            best -= 1.5
        return best

    def _affixed(self, w: str, lang: str) -> float | None:
        """الزوايد (و، ال، ب… / ها، هم، ين…)"""
        words = self._models[lang].words
        best: float | None = None

        def consider(stem: str, cost: float) -> None:
            nonlocal best
            s = words.get(stem)
            if s is None:
                return
            # الأدوات الشائعة (في، من…) مش بتاخد زوايد زي الأسماء: ما نديهاش ميزة إنها شائعة
            value = min(s, -7) - cost
            if best is None or value > best:
                best = value

        if lang == EN:
            for suffix in _EN_SUFFIXES:
                if len(w) < len(suffix) + 3 or not w.endswith(suffix):
                    continue
                stem = w[:-len(suffix)]
                consider(stem, 2.5)
                if suffix not in ("s", "'s"):
                    consider(stem + "e", 3)  # making ← make
            return best
        for prefix in _AR_PREFIXES:
            if not w.startswith(prefix):
                continue
            for suffix in _AR_SUFFIXES:
                if not prefix and not suffix:
                    continue
                if len(w) - len(prefix) - len(suffix) < 3 or not w.endswith(suffix):
                    continue
                stem = w[len(prefix):len(w) - len(suffix)]
                consider(stem, (2 if prefix else 0) + (2 if suffix else 0))
                # ملفاتها ← ملف + ات، شركتنا ← شركه
                if suffix.startswith("ت"):
                    consider(stem + "ه", 3)
        return best


_shared: LanguageModel | None = None
_lock = threading.Lock()


def shared() -> LanguageModel:
    """بيتحمّل أول مرة بس (حوالي نص ثانية)، وينفع يتنادى من أي thread"""
    global _shared
    if _shared is None:
        with _lock:
            if _shared is None:
                _shared = LanguageModel((DATA_DIR / "words-ar.txt").read_text(encoding="utf-8"),
                                        (DATA_DIR / "words-en.txt").read_text(encoding="utf-8"))
    return _shared
