"""
قاموس الجهاز (Enchant، اللي أغلب برامج لينكس بتستخدمه)، لو متسطّب ومعاه قاموس اللغة.
اختياري: من غيره LanguageModel بيقدر يحكم لوحده. كله على الجهاز: مفيش كلمة بتطلع على النت.
"""

from __future__ import annotations

import ctypes
import ctypes.util
import threading

from .letters import AR, EN

_MAX_CACHED = 20_000
_TAGS = {AR: ("ar", "ar_EG", "ar_SA"), EN: ("en_US", "en_GB", "en")}
_VOWELS = set("aeiouyAEIOUY")


class Speller:
    def __init__(self) -> None:
        self._lock = threading.Lock()  # Enchant مش بيستحمل نداء من مكانين في نفس الوقت
        self._lib = None
        self._dicts: dict[str, int | None] | None = None  # None = لسه ما حاولناش
        self._cache: dict[tuple[str, str], bool | None] = {}

    def check(self, word: str, lang: str) -> bool | None:
        """الكلمة صح في القاموس؟ None لو مفيش قاموس للغة دي."""
        if not word:
            return None
        key = (lang, word)
        with self._lock:
            if key in self._cache:
                return self._cache[key]
            if self._dicts is None:
                self._dicts = self._open()
            if len(self._cache) > _MAX_CACHED:
                self._cache.clear()
            self._cache[key] = valid = self._ask(word, lang)
            return valid

    def _ask(self, word: str, lang: str) -> bool | None:
        handle = self._dicts.get(lang)
        if not handle:
            return None
        # كلمة إنجليزي من غير ولا حرف متحرك: القواميس بتفتكرها اختصار وتعدّيها
        if lang == EN and not _VOWELS.intersection(word):
            return False
        data = word.encode("utf-8", "ignore")
        result = self._lib.enchant_dict_check(handle, data, len(data))
        return None if result < 0 else result == 0

    def _open(self) -> dict[str, int | None]:
        try:
            self._lib = lib = ctypes.CDLL(ctypes.util.find_library("enchant-2") or "libenchant-2.so.2")
            lib.enchant_broker_init.restype = ctypes.c_void_p
            lib.enchant_broker_request_dict.restype = ctypes.c_void_p
            lib.enchant_broker_request_dict.argtypes = [ctypes.c_void_p, ctypes.c_char_p]
            lib.enchant_dict_check.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_ssize_t]
            broker = lib.enchant_broker_init()
            if not broker:
                return {}
            return {lang: next((d for t in tags if (d := lib.enchant_broker_request_dict(broker, t.encode()))), None)
                    for lang, tags in _TAGS.items()}
        except (OSError, AttributeError):
            return {}  # مش متسطّب


SPELLER = Speller()
