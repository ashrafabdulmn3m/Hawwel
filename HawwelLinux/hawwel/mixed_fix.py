"""
بيعرف الكلمات اللي اتكتبت بالكيبورد الغلط ويحوّلها، ويسيب الباقي زي ما هو.
"انا اسمي شساقشب ةخاشةثي وشغال لقشحاهؤ يثسهلىثق" ← "انا اسمي ashraf mohamed وشغال graphic designer"

نفس MixedFix.swift و MixedFix.cs بالظبط (لو غيّرت حاجة هنا غيّرها هناك):
1. كل كلمة ليها قراءتين: زي ما هي مكتوبة، أو بعد التحويل. LanguageModel بيدّي كل قراءة درجة.
2. الحكم على الجملة كلها مرة واحدة (Viterbi): بندوّر على أحسن تفسير للكلام كله، مع تكلفة لـ:
   - إن الكلمة اتكتبت بالكيبورد الغلط (onset). لو اللي قبلها غلط برضه، التانية ببلاش تقريباً:
     اللي نسي يغيّر الكيبورد بيكمّل بيه كذا كلمة.
   - إن الكلام اتنقل من لغة للغة (language_switch).
   فالكلمة اللي تنفع في اللغتين ("هس" = is) بتتحكم من اللي حواليها من الناحيتين.
"""

from __future__ import annotations

import unicodedata
from dataclasses import dataclass, replace
from typing import NamedTuple, Optional

from .converter import LayoutConverter, normalize
from .language_model import LanguageModel, shared
from .letters import (AR, EN, SpellCheck, elements, is_arabic_letter, is_ascii_letter, is_letter, is_lower, is_upper,
                      other, split_spaces)

_INF = float("inf")


@dataclass(frozen=True)
class Costs:
    """
    تكاليف القرار. التحويل وانت بتكتب محتاج تأكيد أكتر من الاختصار اللي انت دايس عليه بنفسك.
    margin: فرق الثقة اللي لازم يكون بين التحويل وعدمه.
    """
    onset: float
    margin: float
    stay: float = 0.2
    language_switch: float = 1.8


SHORTCUT = Costs(onset=3, margin=0)
TYPING = Costs(onset=3.5, margin=1.5)


class State(NamedTuple):
    lang: str
    wrong: bool  # الكلمة مكتوبة بالكيبورد الغلط


class FlipReading(NamedTuple):
    """الكلمة بعد التحويل، ودرجتها"""
    text: str
    lang: str
    score: float


@dataclass(frozen=True)
class Token:
    """
    lang: لغة الحروف المكتوبة (None: رقم أو رمز، أو نص عربي ونص إنجليزي). keep_score: درجة الكلمة زي ما هي.
    keyboard_still_wrong: اتصلّحت خلاص، بس الكيبورد لسه على اللغة الغلط (فاللي بعدها غالباً غلط برضه).
    """
    text: str
    lang: Optional[str]
    keep_score: float
    flip: Optional[FlipReading] = None
    is_mixed: bool = False
    keyboard_still_wrong: bool = False


# ---- النص كله (اختصار تصليح الكلام المخلوط) ----

def fix(text: str, converter: LayoutConverter, caps_lock: bool = False, spell: SpellCheck | None = None,
        model: LanguageModel | None = None) -> tuple[str, bool] | None:
    """بيصلّح النص كله: (النص، هل التحويل لعربي). None لو مفيش ولا كلمة محتاجة تتحوّل."""
    pieces: list[tuple[str, bool]] = []
    for piece, is_word in split_spaces(normalize(text)):
        if not is_word:
            pieces.append((piece, False))
            continue
        # كلمة نصها عربي ونصها إنجليزي: لو كلها على بعض كلمة واحدة نسيبها كده، وإلا كل لغة لوحدها
        whole = analyze(piece, converter, caps_lock, spell, model)
        if whole.is_mixed and whole.flip is None:
            pieces.extend((part, True) for part in _split_scripts(piece))
        else:
            pieces.append((piece, True))

    words = [i for i, (_, is_word) in enumerate(pieces) if is_word]
    tokens = [analyze(pieces[i][0], converter, caps_lock, spell, model) for i in words]
    flipped, _, _ = decide(tokens, None, SHORTCUT)

    to_arabic: bool | None = None
    for i, token, flip_it in zip(words, tokens, flipped):
        if flip_it and token.flip:
            pieces[i] = (token.flip.text, True)
            to_arabic = token.flip.lang == AR
    if to_arabic is None:
        return None
    return "".join(p for p, _ in pieces), to_arabic


# ---- الحكم على الجملة (Viterbi) ----

def decide(tokens: list[Token], start: State | None, costs: Costs) -> tuple[list[bool], float, State | None]:
    """
    (أنهي كلمات تتحوّل، الثقة، الحالة بعد آخر كلمة).
    الثقة: الفرق بين "آخر كلمة تتحوّل" و"ما تتحوّلش".
    """
    if not tokens:
        return [], 0, start

    # درجة أحسن طريق لحد كل حالة. الحالة None = لسه مفيش كلام نحكم منه
    scores: list[tuple[State | None, float]] = [(start, 0.0)]
    back: list[list[tuple[State | None, int, bool]]] = []
    for token in tokens:
        # (الحالة، اتحوّلت؟) ← (الدرجة، جاية منين)
        best: dict[tuple[State | None, bool], tuple[float, int]] = {}

        def offer(state: State | None, score: float, at: int, flipped: bool) -> None:
            old = best.get((state, flipped))
            if old is None or score > old[0]:
                best[(state, flipped)] = (score, at)

        for i, (prev, prev_score) in enumerate(scores):
            if token.lang is not None:
                cost = _step(prev, State(token.lang, False), token.keep_score, costs)
                offer(State(token.lang, token.keyboard_still_wrong), prev_score + cost, i, False)
            else:
                # رقم أو رمز: مش بيقول حاجة عن اللغة، فبنكمّل بنفس الحالة
                offer(prev, prev_score + token.keep_score, i, False)
            if token.flip:
                state = State(token.flip.lang, True)
                offer(state, prev_score + _step(prev, state, token.flip.score, costs), i, True)
        scores = [(state, score) for (state, _), (score, _) in best.items()]
        back.append([(state, at, flipped) for (state, flipped), (_, at) in best.items()])

    last = back[-1]
    at = 0
    best_flip = best_keep = -_INF
    for i, (_, score) in enumerate(scores):
        if score > scores[at][1]:
            at = i
        if last[i][2]:
            best_flip = max(best_flip, score)
        else:
            best_keep = max(best_keep, score)
    confidence = -1000.0 if best_flip == -_INF else best_flip - (-1000.0 if best_keep == -_INF else best_keep)
    end = last[at][0]
    result = [False] * len(tokens)
    for n in range(len(back) - 1, -1, -1):
        _, came_from, result[n] = back[n][at]
        at = came_from
    return result, confidence, end


def _step(prev: State | None, cur: State, score: float, costs: Costs) -> float:
    s = score
    if cur.wrong:
        s -= costs.stay if prev == cur else costs.onset
    if prev is not None and prev.lang != cur.lang:
        # الكلمة الدخيلة وسط لغة تانية بتبقى اسم أو مصطلح، مش أداة زي to أو في:
        # فما بنديهاش ميزة إنها شائعة جداً في لغتها
        s = min(s, s - score - 6.5) - costs.language_switch
    return s


# ---- كلمة واحدة ----

@dataclass(frozen=True)
class _Reading:
    """
    text: الكلمة كاملة بالعلامات. parts: أجزاء الكلمة من غير علامات ("and/or" ← and، or).
    must_be_known: تتقبل بس لو كلمة معروفة.
    """
    text: str
    lang: str
    parts: tuple[str, ...]
    penalty: float
    is_original: bool = False
    must_be_known: bool = False


_APOSTROPHE_ENDINGS = {"'s", "'t", "'ll", "'re", "'ve", "'d", "'m"}


def analyze(raw: str, converter: LayoutConverter, caps_lock: bool = False, spell: SpellCheck | None = None,
            model: LanguageModel | None = None) -> Token:
    spell = spell or converter.spell
    model = model or shared()
    keep, flips, is_mixed = _readings_of(raw, converter, caps_lock)

    def score(x: _Reading) -> float:
        total = x.penalty
        for part in x.parts:
            valid = spell(_spelling(part, x.lang), x.lang)
            listed = model.is_listed(part, x.lang)
            known = valid is True or listed
            s = model.score(part, x.lang, valid)
            if x.is_original:
                # صح بلغتها: محتاجين سبب أقوى علشان نغيّرها
                if known:
                    s += 1.5
            elif not known:
                # مش معروفة حتى بعد التحويل (اسم مثلاً): لازم الفرق يكون كبير
                s -= 30 if x.must_be_known else 2
            # "hg'd": الفاصلة العليا في الإنجليزي ليها أشكال محدودة ('s، 't، 'll…)
            mark = part.find("'") if x.lang == EN else -1
            if mark >= 0 and not listed and (part[mark:].lower() not in _APOSTROPHE_ENDINGS
                                             or not (model.is_listed(part[:mark], EN) or (mark > 3 and known))):
                s -= 4
            # HR, CEO, USA… اختصارات: كابيتال قصيرة ومش محتاجة تكون في القاموس
            if x.is_original and not caps_lock and x.lang == EN and 2 <= len(part) <= 5 and all(map(is_upper, part)):
                s = max(s, -8 if len(part) <= 3 else -11)
            total += s
        return total

    # "شكل" الكلمة بعد التحويل بييجي من أحسن قراءة
    flip: FlipReading | None = None
    for r in flips:
        s = score(r)
        if flip is None or s > flip.score:
            flip = FlipReading(r.text, r.lang, s)
    if keep is None:
        return Token(raw, None, 0)

    if is_mixed:
        # مثلاً أول حرف نزل قبل ما الكيبورد يتغيّر: "اello". بتتحوّل بس لو كلها على بعض كلمة معروفة
        split = sum(map(score, keep))
        if flip and flip.score > split + 3 and flip.score > -13:
            return Token(raw, None, split, flip, is_mixed=True)
        return Token(raw, None, 0, is_mixed=True)
    if not keep:
        # "," لوحدها ممكن تكون "و"، و"÷" ممكن تكون "I"
        return Token(raw, None, 0 if flip is None else (-8 if len(elements(raw)) == 1 else -13), flip)
    return Token(raw, keep[0].lang, max(map(score, keep)), flip)


def _spelling(part: str, lang: str) -> str:
    """
    القاموس بيعدّي أي حاجة كابيتال أو مخلوطة (بيفتكرها اختصار)، فبنسأله عن الحروف الصغيرة.
    إلا لو أول حرف بس كابيتال: Cairo صح وcairo غلط.
    """
    if lang != EN:
        return part
    return part if len(part) > 1 and is_upper(part[0]) and not any(map(is_upper, part[1:])) else part.lower()


# ---- قراءات الكلمة ----

_END_MARKS = set("?!\"():.,؟،؛;…«»")
_ARTICLE_PREFIXES = ("وال", "بال", "ال", "لل")


def _readings_of(raw: str, converter: LayoutConverter,
                 caps_lock: bool) -> tuple[list[_Reading] | None, list[_Reading], bool]:
    """
    (keep، flips، نصها عربي ونصها إنجليزي؟)
    keep: قراءتها زي ما هي (None: رقم أو رابط، ما نلمسهاش. فاضية: رمز لوحده). flips: طرق تحويلها.
    """
    token = normalize(raw)
    chars = elements(token)
    if token.startswith("-") and len(chars) <= 3:  # -T
        return None, [], False
    has_arabic = any(map(is_arabic_letter, token))
    has_latin = any(map(is_ascii_letter, chars))

    if not has_arabic and not has_latin:
        # و (حرف العطف) على زرار الفاصلة، وI بـ Shift على الكيبورد العربي بتكتب ÷
        if token == "," and converter.convert("a,").endswith("و"):
            return [], [_Reading("و", AR, ("و",), 0)], False
        if len(chars) == 1 and not token.isascii() and converter.to_english(token) == "I":
            return [], [_Reading("I", EN, ("i",), 0)], False
        # كلمات حروفها كلها رموز على الكيبورد الإنجليزي: ",[,]" = وجود، "[]]" = جدد
        if len(chars) >= 3 and all(c in "[];',./`" for c in token) and any(c in "[];'`" for c in token):
            r = _read(converter.to_arabic(token), AR)
            if r:
                return [], [replace(r, must_be_known=True)], False
        return None, [], False
    lower = token.lower()
    if (any(unicodedata.category(c)[0] == "N" for c in token) or "@" in lower or "://" in lower or lower.startswith("www.")
            or token.startswith("#") or len(chars) > 40):
        return None, [], False

    if has_arabic and has_latin:
        kept = [_read(part, AR if any(map(is_arabic_letter, part)) else EN, original=True) for part in _split_scripts(token)]
        mixed = [_read(o, EN) for o in converter.english_options(token)] + [_read(converter.to_arabic(token), AR)]
        return [r for r in kept if r], [r for r in mixed if r], True

    source = AR if has_arabic else EN
    target = other(source)
    if len(chars) == 1:
        # حرف لوحده: بس a وI و"لا" (زرار B) ليهم معنى
        if target == AR:
            c = converter.convert(token, caps_lock)
            ok = c in ("و", "لا")
        else:
            c = converter.to_english(token).lower()
            ok = c in ("a", "i")
        single = [_Reading("I" if c == "i" else c, target, (c,), 0)] if ok else []
        return [_Reading(token, source, (token,), 0, is_original=True)], single, False

    keep = _read(token, source, original=True) or _Reading(token, source, (token,), -20)
    # كلها كابيتال ومن غير Caps Lock: غالباً اختصار (ID) مش كلمة عربي،
    # أو كابيتال في النص (iOS، eGov): كتابة مقصودة
    letters = [c for c in chars if is_letter(c)]
    deliberate_caps = source == EN and not caps_lock and len(letters) >= 2 and any(map(is_upper, letters[1:]))

    flips: list[_Reading] = []

    def add(r: _Reading | None, extra: float = 0) -> None:
        if r is None or r.text == token or any(f.text == r.text for f in flips):
            return
        # "قط" ← r': حرف واحد وعلامة مش كلمة (إلا a وI)
        joined = "".join(r.parts)
        if len(elements(joined)) <= 1 and joined not in ("a", "A", "i", "I"):
            return
        flips.append(replace(r, penalty=r.penalty - extra - (3 if deliberate_caps else 0), is_original=False))

    def convert_all(s: str, caps: bool) -> list[_Reading]:
        # "لا" = b في العادي، وgh لو طلّعت كلمة معروفة (right)
        out = []
        for i, option in enumerate([converter.convert(s, caps)] if target == AR else converter.english_options(s)):
            r = _read(option, target)
            if r:
                out.append(replace(r, penalty=r.penalty - (1.5 if i else 0)))
        return out

    # 1. الكلمة كلها زي الزراير اللي اتداست: "lvpfh" ← مرحبا، "اثممخو" ← hello,
    for r in convert_all(token, caps_lock):
        add(r)

    # 2. العلامة اللي في الآخر علامة فعلاً (مش حرف في الكيبورد التاني): "hgfdj." ← البيت.
    start, end = 0, len(chars)
    trail = lead = ""
    while end > 0 and chars[end - 1] in _END_MARKS:
        end -= 1
        trail = chars[end] + trail
        if end == 0:
            break
        for r in convert_all("".join(chars[:end]), caps_lock):
            # ";" حرف الكاف على الكيبورد العربي، ونادراً ما بتيجي كعلامة في الآخر
            add(_Reading(r.text + _map_marks(trail, target), target, r.parts, r.penalty - 1.5 * len(elements(trail))),
                extra=5 if ";" in trail else 1)
    while start < end and chars[start] in ('"', "(", "«"):
        lead += chars[start]
        start += 1
    if lead and start < end:
        inner = convert_all("".join(chars[start:end]), caps_lock)
        if inner:
            add(_Reading(_map_marks(lead, target) + inner[0].text + _map_marks(trail, target), target, inner[0].parts,
                         inner[0].penalty - 1.5 * (len(elements(lead)) + len(elements(trail)))))

    # 3. Caps Lock كان شغّال: "LVPFH"
    if target == AR and len(letters) >= 2 and all(map(is_upper, letters)):
        for r in convert_all(token.lower(), False):
            add(r)

    # 4. "الفهمث" = ال + file: كتب ال وبعدين كلمة إنجليزي من غير ما يغيّر الكيبورد
    if target == EN:
        for prefix in _ARTICLE_PREFIXES:
            if len(chars) < len(prefix) + 3 or "".join(chars[:len(prefix)]) != prefix:
                continue
            for r in convert_all("".join(chars[len(prefix):]), caps_lock):
                add(_Reading(prefix + r.text, EN, r.parts, r.penalty - 5, must_be_known=True))
            break
    return [keep], flips, False


def _read(text: str, lang: str, original: bool = False) -> _Reading | None:
    """بيقسم الكلمة لعلامات وكلام باللغة دي. None لو فيها حروف من اللغة التانية."""
    chars = elements(text)
    penalty = 0.0
    start, end = 0, len(chars)
    while start < end and not _is_letter(chars[start], lang):
        # علامة في أول الكلمة: القوس وعلامة التنصيص عاديين، والباقي نادر
        penalty -= 1.5 if chars[start] in "\"'(«-“‘*_[<$" else 7
        start += 1
    while end > start and not _is_letter(chars[end - 1], lang):
        end -= 1
        c = chars[end]
        penalty -= 1.2 if c in ".,!?:;،؟؛…\")'»”’-*_" else 2.5 if c in "]>}" else 5
    if start == end:
        return None
    core = chars[start:end]

    # e.g.، p.m.، U.S.
    if (lang == EN and len(core) >= 3 and len(core) % 2 == 1
            and all(_is_letter(c, EN) if i % 2 == 0 else c == "." for i, c in enumerate(core))):
        return _Reading(text, lang, ("".join(c for c in core if c != "."),), penalty, original)

    parts: list[str] = []
    part = ""
    for i, c in enumerate(core):
        if _is_letter(c, lang) or (lang == EN and c in ("'", "’")):
            # حرف كبير في نص الكلمة: iPhone وGitHub عاديين بس نادرين
            if lang == EN and i > 0 and is_upper(c) and is_lower(core[i - 1]):
                penalty -= 1
            part += "'" if c == "’" else c
        elif is_letter(c):
            return None  # حرف من لغة تانية
        else:
            # رمز في النص: "and/or" و"google.com" عاديين، لكن ";[]" في نص كلمة إنجليزي يبقى كيبورد غلط
            penalty -= 2.5 if c in "-/_.&+" else 8
            if part:
                parts.append(part)
            part = ""
    if part:
        parts.append(part)
    return _Reading(text, lang, tuple(parts), penalty, original) if parts else None


# ---- Helpers ----

def _is_letter(element: str, lang: str) -> bool:
    return all(map(is_arabic_letter, element)) if lang == AR else is_ascii_letter(element)


def _split_scripts(token: str) -> list[str]:
    """"مرحباhello" ← ["مرحبا", "hello"]: كل لغة لوحدها"""
    parts: list[str] = []
    current = ""
    current_lang = None
    for ch in elements(token):
        lang = AR if _is_letter(ch, AR) else EN if _is_letter(ch, EN) else None
        if lang and current_lang and lang != current_lang and current:
            parts.append(current)
            current = ""
        current_lang = lang or current_lang
        current += ch
    if current:
        parts.append(current)
    return parts


_TO_ARABIC_MARKS = str.maketrans("?,;", "؟،؛")
_TO_ENGLISH_MARKS = str.maketrans("؟،؛", "?,;")


def _map_marks(s: str, to: str) -> str:
    """علامات الترقيم حسب اللغة اللي رايحين لها: ? ↔ ؟ ، , ↔ ،"""
    return s.translate(_TO_ARABIC_MARKS if to == AR else _TO_ENGLISH_MARKS)
