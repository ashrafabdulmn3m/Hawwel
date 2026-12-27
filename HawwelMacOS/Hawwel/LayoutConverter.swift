//
//  LayoutConverter.swift
//  Hawwel
//
//  Created by ashraf on 21/10/2026.
//

import Carbon

nonisolated final class LayoutConverter: @unchecked Sendable {
    private var enToAr: [String: String] = [:]
    private var arToEn: [String: String] = [:]
    /// كل حرف بيتكتب بأنهي زرار (وهل محتاج Shift) — علشان نكتب في برامج زي Adobe بالزرار الحقيقي
    private var keys: [String: (code: CGKeyCode, shift: Bool)] = [:]
    /// الكيبوردين اللي اتبنى عليهم الجدول (علشان نعرف نبنيه تاني لو المستخدم غيّر الكيبورد)
    private(set) var layoutIDs: (en: String, ar: String) = ("", "")

    init?() {
        // الكيبوردات اللي المستخدم مفعّلها في System Settings، وبعدها كل اللي متسطّب على الماك
        let enabled = Self.allSourceIDs(includeAllInstalled: false)
        let installed = Self.allSourceIDs(includeAllInstalled: true)

        let (enID, arID) = Self.pickLayouts(enabled: enabled, installed: installed)

        guard let enID, let arID,
              let en = Self.layoutData(id: enID),
              let ar = Self.layoutData(id: arID) else {
            print("Could not find an English or Arabic layout")
            return nil
        }
        self.layoutIDs = (enID, arID)

        // مفاتيح الكيبورد الرئيسية (ما عدا Return و Tab و Space)
        for keyCode in 0...50 where ![36, 48, 49].contains(keyCode) {
            for shift in [false, true] {
                guard let e = Self.char(keyCode, shift, en),
                      let a = Self.char(keyCode, shift, ar) else { continue }
                enToAr[e] = a
                arToEn[a] = e
                if keys[e] == nil { keys[e] = (CGKeyCode(keyCode), shift) }
                if keys[a] == nil { keys[a] = (CGKeyCode(keyCode), shift) }
            }
        }
    }

    /// يحوّل النص تلقائياً حسب الاتجاه.
    /// capsLock: حالة Caps Lock وقت التحويل، علشان الحروف الكبيرة بسببه ما تتحوّلش كأنها Shift.
    func convert(_ text: String, capsLock: Bool = false) -> String {
        let text = Self.normalize(text)
        if isToArabic(text) { return map(fixCapsLock(text, capsLock: capsLock), enToAr) }
        return Self.mapWords(text) { bestEnglish($0) }
    }

    /// زرار B بيكتب "لا"، وكمان G وبعده H بيكتبوا "لا": فـ "قهلاف" ممكن تكون ribt أو right.
    /// بنرجّع كل الاحتمالات (لحد 3 مرات في الكلمة).
    func englishOptions(_ word: String) -> [String] {
        let first = map(Self.normalize(word), arToEn)
        let pieces = Self.normalize(word).components(separatedBy: "لا")
        guard arToEn["لا"] == "b", (2...4).contains(pieces.count) else { return [first] }
        var options = [map(pieces[0], arToEn)]
        for piece in pieces.dropFirst() {
            let rest = map(piece, arToEn)
            options = options.flatMap { [$0 + "b" + rest, $0 + "gh" + rest] }
        }
        return options
    }

    private func bestEnglish(_ word: String) -> String {
        let options = englishOptions(word)
        guard options.count > 1 else { return options[0] }
        func score(_ s: String) -> Double {
            let core = s.trimmingCharacters(in: .punctuationCharacters)
            return LanguageModel.shared.score(core, .en, valid: Speller.shared.isValid(core.lowercased(), .en))
        }
        return options.max { score($0) < score($1) } ?? options[0]
    }

    /// بيطبّق التحويل على كل كلمة لوحدها والمسافات زي ما هي.
    /// بنمشي على الـ scalars: التشكيل (اللي هو الحروف الكابيتال، زي "ً" = W) بيلزق في المسافة اللي قبله.
    private static func mapWords(_ text: String, _ convert: (String) -> String) -> String {
        var out = "", word = ""
        for s in text.unicodeScalars {
            if s.properties.isWhitespace {
                if !word.isEmpty { out += convert(word); word = "" }
                out.unicodeScalars.append(s)
            } else {
                word.unicodeScalars.append(s)
            }
        }
        return word.isEmpty ? out : out + convert(word)
    }

    /// تحويل في اتجاه محدد: الحروف اللي بلغة تانية بتفضل زي ما هي ("اello" ← "hello")
    func toEnglish(_ text: String) -> String { map(Self.normalize(text), arToEn) }
    func toArabic(_ text: String) -> String { map(Self.normalize(text), enToAr) }

    /// برامج زي After Effects بتنسخ العربي بأشكال الحروف المتشكّلة (Presentation Forms: ﻣ ﺮ ﺣ ﺒ ﺎ ﻻ)
    /// بدل الحروف العادية (م ر ح ب ا لا)، ومعاها علامات اتجاه مخفية. بنرجّعها للحروف العادية الأول.
    static func normalize(_ text: String) -> String {
        var out = ""
        for ch in text {
            let scalars = ch.unicodeScalars
            // علامات الاتجاه المخفية (LRM/RLM/LRE…/LRI…) ملهاش لازمة في التحويل
            if scalars.allSatisfy({ (0x200E...0x200F).contains($0.value) || (0x202A...0x202E).contains($0.value)
                                    || (0x2066...0x2069).contains($0.value) }) { continue }
            if scalars.contains(where: { (0xFB50...0xFDFF).contains($0.value) || (0xFE70...0xFEFF).contains($0.value) }) {
                out += String(ch).precomposedStringWithCompatibilityMapping // NFKC: ﻣ → م، ﻻ → لا
            } else {
                out.append(ch)
            }
        }
        return out
    }

    /// النص هيتحوّل لعربي؟ (لو أغلب حروفه لاتيني)
    func isToArabic(_ text: String) -> Bool {
        let text = Self.normalize(text)
        let latin = text.unicodeScalars.filter { $0.properties.isAlphabetic && $0.isASCII }.count
        let arabic = text.unicodeScalars.filter { (0x0600...0x06FF).contains($0.value) }.count
        return latin > arabic
    }

    /// الزرار اللي بيكتب الحرف ده (في الكيبورد الإنجليزي أو العربي)
    func key(for character: String) -> (code: CGKeyCode, shift: Bool)? {
        if character == " " { return (49, false) } // Space
        return keys[character]
    }

    /// كيبورد الماك الحالي (علشان نرجّعه بعد الكتابة لو المستخدم مش عايز التبديل)
    static func currentInputSourceID() -> String? {
        guard let src = TISCopyCurrentKeyboardInputSource()?.takeRetainedValue(),
              let p = TISGetInputSourceProperty(src, kTISPropertyInputSourceID) else { return nil }
        return Unmanaged<CFString>.fromOpaque(p).takeUnretainedValue() as String
    }

    /// بيغيّر كيبورد الماك للكيبورد ده، لو المستخدم مفعّله.
    static func selectInputSource(id: String) {
        let filter = [kTISPropertyInputSourceID as String: id] as CFDictionary
        guard let list = TISCreateInputSourceList(filter, false)?.takeRetainedValue() as? [TISInputSource],
              let src = list.first else { return }
        TISSelectInputSource(src)
    }

    /// لو Caps Lock شغّال: كل حرف لاتيني ظاهر بعكس الـ Shift الحقيقي، فنقلب حالته.
    /// لو مقفول لكن كل الحروف كبيرة (والمستخدم قفله بعد الكتابة): نصغّرها.
    private func fixCapsLock(_ text: String, capsLock: Bool) -> String {
        if capsLock { return transformASCII(text, swap: true) }

        let letters = text.filter { $0.isASCII && $0.isLetter }
        let upper = letters.filter { $0.isUppercase }.count
        let lower = letters.count - upper
        return (upper >= 2 && lower == 0) ? transformASCII(text, swap: false) : text
    }

    // swap = true: يقلب حالة الحروف اللاتينية، swap = false: يصغّر الكبيرة بس (ASCII فقط)
    private func transformASCII(_ text: String, swap: Bool) -> String {
        String(text.map { c -> Character in
            guard c.isASCII, c.isLetter else { return c }
            if c.isUppercase { return Character(c.lowercased()) }
            return swap ? Character(c.uppercased()) : c
        })
    }

    private func map(_ text: String, _ table: [String: String]) -> String {
        // scalars مش حروف: "جّ" حرفين على الكيبورد (ج وشدّة)
        let chars = text.unicodeScalars.map(String.init)
        var out = ""
        var i = 0
        while i < chars.count {
            // نجرب حرفين الأول (علشان "لا")
            if i + 1 < chars.count, let m = table[chars[i] + chars[i + 1]] {
                out += m; i += 2; continue
            }
            out += table[chars[i]] ?? chars[i]
            i += 1
        }
        return out
    }

    // MARK: - Helpers

    /// يختار الكيبورد الإنجليزي والعربي: المفعّل الأول، وبعدين المتسطّب.
    static func pickLayouts(enabled: [String], installed: [String]) -> (en: String?, ar: String?) {
        // الإنجليزي: US الأول، وبعدين ABC
        let isUS: (String) -> Bool = { $0 == "com.apple.keylayout.US" }
        let isABC: (String) -> Bool = { $0 == "com.apple.keylayout.ABC" }
        // العربي: Arabic-PC الأول، وبعدين أي كيبورد عربي تاني (Arabic، Arabic-QWERTY…)
        let isArabicPC: (String) -> Bool = { $0 == "com.apple.keylayout.ArabicPC" }
        let isArabic: (String) -> Bool = { $0.hasPrefix("com.apple.keylayout.Arabic") }

        // نفضّل اللي المستخدم بيكتب بيه فعلاً، ولو مش مفعّل نرجع للمتسطّب
        let en = enabled.first(where: isUS) ?? enabled.first(where: isABC)
            ?? installed.first(where: isUS) ?? installed.first(where: isABC)
        let ar = enabled.first(where: isArabicPC) ?? enabled.first(where: isArabic)
            ?? installed.first(where: isArabicPC) ?? installed.first(where: isArabic)

        return (en, ar)
    }

    static func allSourceIDs(includeAllInstalled: Bool) -> [String] {
        let list = TISCreateInputSourceList(nil, includeAllInstalled).takeRetainedValue() as! [TISInputSource]
        return list.compactMap { src in
            guard let p = TISGetInputSourceProperty(src, kTISPropertyInputSourceID) else { return nil }
            return Unmanaged<CFString>.fromOpaque(p).takeUnretainedValue() as String
        }.filter { $0.contains("keylayout") }
    }

    private static func layoutData(id: String) -> Data? {
        let filter = [kTISPropertyInputSourceID as String: id] as CFDictionary
        guard let list = TISCreateInputSourceList(filter, true)?.takeRetainedValue() as? [TISInputSource],
              let src = list.first,
              let p = TISGetInputSourceProperty(src, kTISPropertyUnicodeKeyLayoutData) else { return nil }
        return Unmanaged<CFData>.fromOpaque(p).takeUnretainedValue() as Data
    }

    private static func char(_ keyCode: Int, _ shift: Bool, _ layout: Data) -> String? {
        var dead: UInt32 = 0
        var length = 0
        var buf = [UniChar](repeating: 0, count: 4)
        let mods: UInt32 = shift ? UInt32(shiftKey >> 8) & 0xFF : 0
        let status = layout.withUnsafeBytes { raw -> OSStatus in
            let ptr = raw.bindMemory(to: UCKeyboardLayout.self).baseAddress!
            return UCKeyTranslate(ptr, UInt16(keyCode), UInt16(kUCKeyActionDown), mods,
                                  UInt32(LMGetKbdType()), OptionBits(kUCKeyTranslateNoDeadKeysBit),
                                  &dead, buf.count, &length, &buf)
        }
        guard status == noErr, length > 0 else { return nil }
        let s = String(utf16CodeUnits: buf, count: length)
        return s.unicodeScalars.allSatisfy { $0.value >= 32 } ? s : nil
    }
}
