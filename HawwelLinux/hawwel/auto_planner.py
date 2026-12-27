"""
قرار التحويل التلقائي: الكلمة اللي لسه مكتوبة تتحوّل ولا لأ (من غير أي كيبورد أو شاشة، علشان نقدر نختبره).

بنحكم على الكلمة ومعاها الكلمات اللي قبلها على طول. لو الكلمة دي وضّحت إن اللي قبلها كان غلط برضه
("هى فاث" ← in the)، بيتصلّحوا مع بعض. نفس AutoPlanner.cs.
"""

from __future__ import annotations

from typing import AbstractSet, NamedTuple, Optional, Sequence

from .converter import LayoutConverter
from .language_model import LanguageModel
from .letters import AR, EN, SpellCheck
from .mixed_fix import TYPING, State, Token, analyze, decide

MAX_HISTORY = 6  # أكتر عدد كلمات بنرجعله


class Word(NamedTuple):
    """
    كلمة خلصت ولسه المؤشر بعدها على طول. before: حالة الكلام قبلها.
    original: لو إحنا حوّلناها، كانت مكتوبة إزاي قبل التحويل.
    """
    text: str
    before: Optional[State]
    original: Optional[str]


class Change(NamedTuple):
    """old: الكلام اللي على الشاشة (الكلمة الحالية واللي قبلها لو هتتصلّح معاها)"""
    old: list
    new: list
    to_arabic: bool


def plan(word: str, history: Sequence[Word], state: State | None, converter: LayoutConverter, caps_lock: bool,
         ignored: AbstractSet[str], keyboard_stays: bool = False, spell: SpellCheck | None = None,
         model: LanguageModel | None = None) -> tuple[Change | None, State | None]:
    """
    (التبديل لو فيه، حالة الكلام بعد الكلمة دي).
    keyboard_stays: الكيبورد مش هيتغيّر بعد التحويل، يعني الكلمة الجاية هتتكتب غلط برضه.
    """
    if word in ignored:
        return None, state
    current = analyze(word, converter, caps_lock, spell, model)
    flip = current.flip
    if flip is None:
        return None, State(current.lang, False) if current.lang else state

    tokens = []
    for w in history:
        t = analyze(w.text, converter, caps_lock, spell, model)
        if w.original is not None or w.text in ignored:
            t = Token(t.text, t.lang, t.keep_score, keyboard_still_wrong=w.original is not None and keyboard_stays)
        tokens.append(t)
    tokens.append(current)

    flipped, confidence, _ = decide(tokens, history[0].before if history else state, TYPING)
    if not flipped[-1] or confidence <= TYPING.margin:
        # مش هتتحوّل. لو إحنا متأكدين إنها صح، هي اللي بتقول لغة الكلام
        return None, State(current.lang, False) if confidence < -1.5 and current.lang else state

    # الكلمات اللي قبلها على طول واللي طلعت غلط برضه
    old, new = [word], [flip.text]
    for i in range(len(history) - 1, -1, -1):
        f = tokens[i].flip
        if not flipped[i] or f is None or f.lang != flip.lang:
            break
        old.insert(0, history[i].text)
        new.insert(0, f.text)
    return Change(old, new, flip.lang == AR), State(flip.lang, keyboard_stays)


def language_of(text: str) -> str | None:
    """لغة آخر كام كلمة في الكلام (None: مش واضح)"""
    tail = text[-60:]
    arabic = sum(1 for c in tail if "\u0621" <= c <= "\u064a")
    latin = sum(1 for c in tail if c.isascii() and c.isalpha())
    if arabic + latin < 3:
        return None
    if arabic >= (arabic + latin) * 0.7:
        return AR
    if latin >= (arabic + latin) * 0.7:
        return EN
    return None
