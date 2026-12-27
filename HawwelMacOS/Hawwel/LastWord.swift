import AppKit
import ApplicationServices

/// لو المستخدم داس الاختصار ومفيش كلام محدد: بنحدد آخر كلمة قبل المؤشر علشان تتحوّل.
///
/// الكلمة = كل الحروف اللي قبل المؤشر لحد أول مسافة (ومعاها المسافات اللي بعدها لو فيه).
/// مش بنعتمد على حدود الكلمة بتاعة الماك علشان الكلام المكتوب غلط فيه رموز
/// (مثلاً "كيف" بالكيبورد الإنجليزي = ";dt") والماك بيعتبر ";" فاصل بين كلمتين.
nonisolated enum LastWord {

    enum Scope {
        /// آخر كلمة قبل المؤشر (قلب الكلام)
        case word
        /// السطر لحد المؤشر (تصليح الكلام المخلوط: بيحوّل الكلمات الغلط بس، فآمن ناخد السطر كله)
        case line
    }

    /// بيحدد آخر كلمة أو السطر. بيرجع true لو اتحدد (أو اتبعتت ضغطات التحديد في البرامج اللي مش بتدعم Accessibility).
    @MainActor static func select(_ scope: Scope = .word, inOwnApp: Bool) -> Bool {
        if inOwnApp { return selectInOwnTextView(scope) }
        switch selectWithAccessibility(scope) {
        case .selected: return true
        case .nothingToSelect: return false
        case .unsupported:
            // برامج زي Adobe والترمينال: نحدد بالكيبورد (⌥⇧← للكلمة، ⌘⇧← للسطر) زي ما المستخدم كان هيعمل
            pressSelect(scope, left: true)
            return true
        }
    }

    /// لو ⌥⇧← ما حددتش حاجة (المؤشر في آخر سطر عربي: الشمال فيه = لقدّام)، نجرب ⌥⇧→
    static func selectOtherDirection(_ scope: Scope = .word) {
        pressSelect(scope, left: false)
    }

    // MARK: - Accessibility

    private enum Result { case selected, nothingToSelect, unsupported }

    private static func selectWithAccessibility(_ scope: Scope) -> Result {
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, 0.5)
        guard let focused = copy(system, kAXFocusedUIElementAttribute).map({ $0 as! AXUIElement }) else {
            return .unsupported
        }
        // خانات الباسورد: ما نلمسهاش خالص
        if let role = copy(focused, kAXRoleAttribute) as? String, role == "AXSecureTextField" { return .nothingToSelect }
        if let sub = copy(focused, kAXSubroleAttribute) as? String, sub == kAXSecureTextFieldSubrole as String {
            return .nothingToSelect
        }

        guard let rangeValue = copy(focused, kAXSelectedTextRangeAttribute),
              CFGetTypeID(rangeValue) == AXValueGetTypeID() else { return .unsupported }
        var selected = CFRange()
        guard AXValueGetValue(rangeValue as! AXValue, .cfRange, &selected) else { return .unsupported }

        var settable: DarwinBoolean = false
        guard AXUIElementIsAttributeSettable(focused, kAXSelectedTextRangeAttribute as CFString, &settable) == .success,
              settable.boolValue else { return .unsupported }

        // الكلام اللي قبل المؤشر بس (من غير ما نقرا الخانة كلها لو كبيرة)
        let cursor = selected.location
        guard cursor > 0 else { return .nothingToSelect }
        let start = max(0, cursor - (scope == .word ? 200 : 4000))
        guard let before = string(focused, from: start, length: cursor - start) else { return .unsupported }

        let wordLength = scope == .word ? lastWordLength(in: before) : lineLength(in: before)
        guard wordLength > 0 else { return .nothingToSelect }

        var range = CFRange(location: cursor - wordLength, length: wordLength)
        guard let newValue = AXValueCreate(.cfRange, &range),
              AXUIElementSetAttributeValue(focused, kAXSelectedTextRangeAttribute as CFString, newValue) == .success
        else { return .unsupported }
        return .selected
    }

    /// الكلام اللي قبل المؤشر في الخانة اللي عليها الكيبورد (nil لو البرنامج مش بيدعم Accessibility).
    /// ممكن تستنى البرنامج التاني، فما تتناداش من thread الكيبورد.
    static func textBeforeCursor(maxLength: Int) -> String? {
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, 0.5)
        guard let focusedRef = copy(system, kAXFocusedUIElementAttribute),
              CFGetTypeID(focusedRef) == AXUIElementGetTypeID() else { return nil }
        let focused = focusedRef as! AXUIElement
        var range = CFRange()
        guard let rangeRef = copy(focused, kAXSelectedTextRangeAttribute), CFGetTypeID(rangeRef) == AXValueGetTypeID(),
              AXValueGetValue(rangeRef as! AXValue, .cfRange, &range), range.location >= 0 else { return nil }
        guard range.location > 0 else { return "" }
        let start = max(0, range.location - maxLength)
        return string(focused, from: start, length: range.location - start)
    }

    /// جزء من الكلام اللي في الخانة (بنفس عدّ الحروف بتاع Accessibility: UTF-16)
    private static func string(_ element: AXUIElement, from location: Int, length: Int) -> String? {
        var range = CFRange(location: location, length: length)
        if let param = AXValueCreate(.cfRange, &range) {
            var out: CFTypeRef?
            if AXUIElementCopyParameterizedAttributeValue(element, kAXStringForRangeParameterizedAttribute as CFString,
                                                          param, &out) == .success, let s = out as? String,
               (s as NSString).length == length {
                return s
            }
        }
        // بعض البرامج مش بتدعم الجزء: نقرا الخانة كلها
        guard let all = copy(element, kAXValueAttribute) as? String else { return nil }
        let ns = all as NSString
        guard location + length <= ns.length else { return nil }
        return ns.substring(with: NSRange(location: location, length: length))
    }

    private static func copy(_ element: AXUIElement, _ attribute: String) -> CFTypeRef? {
        var out: CFTypeRef?
        return AXUIElementCopyAttributeValue(element, attribute as CFString, &out) == .success ? out : nil
    }

    /// طول آخر كلمة في الآخر (بالـ UTF-16)، ومعاها المسافات اللي بعدها.
    /// لو قبل المؤشر سطر جديد على طول: مفيش كلمة.
    static func lastWordLength(in text: String) -> Int {
        // scalars مش حروف: التشكيل في أول الكلمة ("ًاشف" = What) بيلزق في المسافة اللي قبله
        let chars = Array(text.unicodeScalars)
        var i = chars.count
        while i > 0, chars[i - 1] == " " || chars[i - 1] == "\t" || chars[i - 1] == "\u{00A0}" { i -= 1 }
        let wordEnd = i
        while i > 0, !chars[i - 1].properties.isWhitespace { i -= 1 }
        guard i < wordEnd else { return 0 }
        return chars[i...].reduce(0) { $0 + UTF16.width($1) }
    }

    /// طول السطر من أوله لحد المؤشر (بالـ UTF-16)، لو فيه كلام مش مسافات بس
    static func lineLength(in text: String) -> Int {
        let ns = text as NSString
        let lineBreak = ns.rangeOfCharacter(from: .newlines, options: .backwards)
        let line = lineBreak.location == NSNotFound ? text : ns.substring(from: lineBreak.location + lineBreak.length)
        return line.contains(where: { !$0.isWhitespace }) ? (line as NSString).length : 0
    }

    // MARK: - كارت "جرّب هنا" (جوّه حوّل نفسه)

    @MainActor private static func selectInOwnTextView(_ scope: Scope) -> Bool {
        guard let tv = NSApp.keyWindow?.firstResponder as? NSTextView else { return false }
        let cursor = tv.selectedRange().location
        let ns = tv.string as NSString
        guard cursor > 0, cursor <= ns.length else { return false }
        let before = ns.substring(to: cursor)
        let n = scope == .word ? lastWordLength(in: before) : lineLength(in: before)
        guard n > 0 else { return false }
        tv.setSelectedRange(NSRange(location: cursor - n, length: n))
        return true
    }

    // MARK: - الكيبورد

    private static func pressSelect(_ scope: Scope, left: Bool) {
        let key: CGKeyCode = left ? 123 : 124 // ← / →
        let src = CGEventSource(stateID: .combinedSessionState)
        for down in [true, false] {
            let e = CGEvent(keyboardEventSource: src, virtualKey: key, keyDown: down)
            e?.flags = [scope == .word ? .maskAlternate : .maskCommand, .maskShift, .maskSecondaryFn, .maskNumericPad]
            e?.post(tap: .cghidEventTap)
        }
    }
}
