"""
لو المستخدم داس الاختصار ومفيش كلام محدد: بنحسب آخر كلمة قبل المؤشر علشان تتحوّل. نفس LastWord.cs.

الكلمة = كل الحروف اللي قبل المؤشر لحد أول مسافة (ومعاها المسافات اللي بعدها لو فيه).
مش بنعتمد على حدود الكلمة بتاعة البرنامج علشان الكلام المكتوب غلط فيه رموز
(مثلاً "كيف" بالكيبورد الإنجليزي = ";dt") والبرامج بتعتبر ";" فاصل بين كلمتين.
"""

from __future__ import annotations

from typing import Callable, NamedTuple

_EMBEDDED_OBJECT = "\ufffc"  # مكان صورة أو زرار جوّه الكلام


def word_length(text: str) -> int:
    """
    طول آخر كلمة في الآخر، ومعاها المسافات اللي بعدها. لو قبل المؤشر سطر جديد على طول: مفيش كلمة.
    """
    i = len(text)
    while i > 0 and text[i - 1] in " \t\u00a0":
        i -= 1
    end = i
    while i > 0 and not (text[i - 1].isspace() or text[i - 1] == _EMBEDDED_OBJECT):
        i -= 1
    return len(text) - i if i < end else 0


def split(selected: str) -> tuple[str, str]:
    """
    الكلام اللي اتحدد بالكيبورد ممكن يبقى فيه أكتر من كلمة: الأول يرجع زي ما هو، والكلمة هي اللي تتحوّل.
    """
    n = word_length(selected)
    return selected[:len(selected) - n], selected[len(selected) - n:]


class Found(NamedTuple):
    """
    before: كلام اتحدد قبل الكلمة غصب عننا وهيرجع زي ما هو.
    collapse_left: السهم اللي بيشيل التحديد ويرجّع المؤشر مكانه.
    """
    before: str
    word: str
    collapse_left: bool


def find_word_with_keys(extend: Callable[[bool], "str | None"], collapse: Callable[[bool], None]) -> Found | None:
    """
    بيحدد آخر كلمة قبل المؤشر بـ Ctrl+Shift+سهم وبس. البرامج بتقف عند الرموز (";" كلمة لوحدها)،
    فبنوسّع التحديد لحد ما نلاقي مسافة قبل الكلمة أو نوصل لأول الخانة.
    برامج GNOME مختلفة شوية: بتعدّي الرموز، والسهم لقدّام فيها بيقف في آخر الكلمة مش أول اللي بعدها.

    extend(left): بيوسّع التحديد كلمة ناحية الشمال أو اليمين، ويرجّع الكلام المحدد (None لو مفيش).
    collapse(left): سهم من غير Shift: بيشيل التحديد ويحط المؤشر على طرفه.
    """
    # في السطر العربي الشمال = لقدّام، فلو طلع إنه الاتجاه الغلط بنجرّب التاني
    for left in (True, False):
        text = extend(left)
        if text is None:
            continue
        smaller = text
        wrong_way, sure, too_long = _is_ahead(text), False, False
        steps = 1
        while not wrong_way and not (sure and split(text)[0]):
            too_long = steps > 10
            if too_long:
                break
            longer = extend(left)
            if longer is None or len(longer) <= len(text):
                break
            # التحديد كبر من الآخر: ده الكلام اللي بعد المؤشر مش اللي قبله
            wrong_way = not longer.endswith(text)
            if wrong_way:
                break
            sure = sure or not longer.startswith(text)
            smaller = text
            text = longer
            steps += 1
        if wrong_way or too_long:
            collapse(not left)
            if too_long:
                return None
            continue
        if not sure:
            # وصلنا لطرف الخانة من غير ما نعرف الاتجاه: ممكن يكون الكلام اللي بعد المؤشر في سطر عربي. لو فيه كلام
            # على الناحية التانية كمان مش هنعرف مين فيهم اللي قبل المؤشر، فما نلمسش حاجة
            collapse(not left)
            other = extend(not left)
            if other is not None:
                collapse(left)
                if not _is_ahead(other):
                    return None
            for _ in range(steps):
                if extend(left) is None:
                    return None

        before, word = split(text)
        if word and before and word == smaller:
            # آخر خطوة كانت زيادة: نرجع فيها علشان ما نلمسش غير الكلمة
            if extend(not left) == word:
                return Found("", word, not left)
            again = extend(left)
            if again == word:
                return Found("", word, not left)
            if again != text:
                word = ""
        if word:
            return Found(before, word, not left)
        collapse(not left)
        return None
    return None


def _is_ahead(selected: str) -> bool:
    """الكلام اللي قبل المؤشر بيتحدد من أول كلمة. لو بيبدأ بمسافة وبعدها كلمة، يبقى ده اللي بعد المؤشر."""
    return selected[0].isspace() and any(c.isalnum() for c in selected)
