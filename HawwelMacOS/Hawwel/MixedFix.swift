import Foundation

/// بيعرف الكلمات اللي اتكتبت بالكيبورد الغلط ويحوّلها، ويسيب الباقي زي ما هو.
/// "انا اسمي شساقشب ةخاشةثي وشغال لقشحاهؤ يثسهلىثق" ← "انا اسمي ashraf mohamed وشغال graphic designer"
///
/// 1. كل كلمة ليها قراءتين: زي ما هي مكتوبة، أو بعد التحويل. LanguageModel بيدّي كل قراءة درجة.
/// 2. الحكم على الجملة كلها مرة واحدة (Viterbi): بندوّر على أحسن تفسير للكلام كله، مع تكلفة لـ:
///    - إن الكلمة اتكتبت بالكيبورد الغلط (onset). لو اللي قبلها غلط برضه، التانية ببلاش تقريباً:
///      اللي نسي يغيّر الكيبورد بيكمّل بيه كذا كلمة.
///    - إن الكلام اتنقل من لغة للغة (switchCost).
///    فالكلمة اللي تنفع في اللغتين ("هس" = is) بتتحكم من اللي حواليها من الناحيتين.
nonisolated enum MixedFix {

    /// تكاليف القرار. التحويل وانت بتكتب محتاج تأكيد أكتر من الاختصار اللي انت دايس عليه بنفسك.
    struct Costs {
        var onset: Double
        var stay = 0.2
        var languageSwitch = 1.8
        /// فرق الثقة اللي لازم يكون بين التحويل وعدمه
        var margin: Double

        static let shortcut = Costs(onset: 3, margin: 0)
        static let typing = Costs(onset: 3.5, margin: 1.5)
    }

    // MARK: - النص كله (اختصار تصليح الكلام المخلوط)

    /// بيصلّح النص كله. بيرجّع nil لو مفيش ولا كلمة محتاجة تتحوّل.
    static func fix(_ text: String, converter: LayoutConverter, capsLock: Bool) -> (text: String, toArabic: Bool)? {
        var pieces: [(text: String, isWord: Bool)] = []
        var token = ""
        func flush() {
            guard !token.isEmpty else { return }
            // كلمة نصها عربي ونصها إنجليزي: لو كلها على بعض كلمة واحدة نسيبها كده، وإلا كل لغة لوحدها
            let whole = analyze(token, converter: converter, capsLock: capsLock)
            pieces += whole.isMixed && whole.flip == nil ? splitScripts(token).map { ($0, true) } : [(token, true)]
            token = ""
        }
        // scalars مش حروف: التشكيل في أول الكلمة ("ًاشف" = What) بيلزق في المسافة اللي قبله
        for s in LayoutConverter.normalize(text).unicodeScalars {
            if s.properties.isWhitespace { flush(); pieces.append((String(s), false)) } else { token.unicodeScalars.append(s) }
        }
        flush()

        let words = pieces.indices.filter { pieces[$0].isWord }
        let tokens = words.map { analyze(pieces[$0].text, converter: converter, capsLock: capsLock) }
        let path = decide(tokens, costs: .shortcut)

        var lastToArabic: Bool?
        for (n, index) in words.enumerated() where path.flipped[n] {
            guard let flip = tokens[n].flip else { continue }
            pieces[index].text = flip.text
            lastToArabic = flip.lang == .ar
        }
        guard let lastToArabic else { return nil }
        return (pieces.map(\.text).joined(), lastToArabic)
    }

    // MARK: - الحكم على الجملة (Viterbi)

    struct State: Equatable {
        var lang: Lang
        /// الكلمة مكتوبة بالكيبورد الغلط
        var wrong: Bool
    }

    /// flipped: أنهي كلمات تتحوّل. confidence: الفرق بين "آخر كلمة تتحوّل" و"ما تتحوّلش".
    static func decide(_ tokens: [Token], start: State? = nil, costs: Costs)
        -> (flipped: [Bool], confidence: Double, last: State?) {
        /// درجة أحسن طريق لحد كل حالة. nil في المفتاح = لسه مفيش كلام نحكم منه
        var scores: [(state: State?, score: Double)] = [(start, 0)]
        var back: [[(state: State?, from: Int, flipped: Bool)]] = []

        for token in tokens {
            var next: [(state: State?, score: Double, from: Int, flipped: Bool)] = []
            func offer(_ state: State?, _ score: Double, _ from: Int, _ flipped: Bool) {
                if let i = next.firstIndex(where: { $0.state == state && $0.flipped == flipped }) {
                    if score > next[i].score { next[i] = (state, score, from, flipped) }
                } else {
                    next.append((state, score, from, flipped))
                }
            }
            for (i, prev) in scores.enumerated() {
                if let lang = token.lang {
                    let cost = step(prev.state, State(lang: lang, wrong: false), token.keepScore, costs)
                    offer(State(lang: lang, wrong: token.keyboardStillWrong), prev.score + cost, i, false)
                } else {
                    // رقم أو رمز: مش بيقول حاجة عن اللغة، فبنكمّل بنفس الحالة
                    offer(prev.state, prev.score + token.keepScore, i, false)
                }
                if let flip = token.flip {
                    let state = State(lang: flip.lang, wrong: true)
                    offer(state, prev.score + step(prev.state, state, flip.score, costs), i, true)
                }
            }
            scores = next.map { ($0.state, $0.score) }
            back.append(next.map { ($0.state, $0.from, $0.flipped) })
        }

        guard let last = back.last, var at = scores.indices.max(by: { scores[$0].score < scores[$1].score }) else {
            return ([], 0, start)
        }
        let bestFlip = last.indices.filter { last[$0].flipped }.map { scores[$0].score }.max()
        let bestKeep = last.indices.filter { !last[$0].flipped }.map { scores[$0].score }.max()
        let confidence = bestFlip.map { $0 - (bestKeep ?? -1000) } ?? -1000
        let end = last[at].state
        var flipped = [Bool](repeating: false, count: tokens.count)
        for n in back.indices.reversed() {
            flipped[n] = back[n][at].flipped
            at = back[n][at].from
        }
        return (flipped, confidence, end)
    }

    private static func step(_ prev: State?, _ cur: State, _ score: Double, _ costs: Costs) -> Double {
        var s = score
        if cur.wrong { s -= prev == cur ? costs.stay : costs.onset }
        if let prev, prev.lang != cur.lang {
            // الكلمة الدخيلة وسط لغة تانية بتبقى اسم أو مصطلح، مش أداة زي to أو في:
            // فما بنديهاش ميزة إنها شائعة جداً في لغتها
            s = min(s, s - score - 6.5) - costs.languageSwitch
        }
        return s
    }

    // MARK: - كلمة واحدة

    struct Token {
        let text: String
        /// لغة الحروف المكتوبة (nil: رقم أو رمز، أو نص عربي ونص إنجليزي)
        let lang: Lang?
        var isMixed = false
        /// درجة الكلمة زي ما هي
        let keepScore: Double
        /// اتصلّحت خلاص، بس الكيبورد لسه على اللغة الغلط (فاللي بعدها غالباً غلط برضه)
        var keyboardStillWrong = false
        /// الكلمة بعد التحويل، ودرجتها
        let flip: (text: String, lang: Lang, score: Double)?
    }

    static func analyze(_ raw: String, converter: LayoutConverter, capsLock: Bool,
                        speller: Speller = .shared, model: LanguageModel = .shared) -> Token {
        let r = readings(of: raw, converter: converter, capsLock: capsLock)
        func score(_ x: Reading) -> Double {
            x.penalty + x.parts.reduce(0) { sum, part in
                let valid = speller.isValid(spelling(part, x.lang), x.lang)
                let known = valid == true || model.isListed(part, x.lang)
                var s = model.score(part, x.lang, valid: valid)
                if x.isOriginal {
                    // صح بلغتها: محتاجين سبب أقوى علشان نغيّرها
                    if known { s += 1.5 }
                } else if !known {
                    // مش معروفة حتى بعد التحويل (اسم مثلاً): لازم الفرق يكون كبير
                    s -= x.mustBeKnown ? 30 : 2
                }
                // "hg'd": الفاصلة العليا في الإنجليزي ليها أشكال محدودة ('s، 't، 'll…)
                if x.lang == .en, let i = part.firstIndex(of: "'"), !model.isListed(part, .en),
                   !["'s", "'t", "'ll", "'re", "'ve", "'d", "'m"].contains(part[i...].lowercased())
                    || !(model.isListed(String(part[..<i]), .en) || (part[..<i].count > 3 && known)) { s -= 4 }
                // HR, CEO, USA… اختصارات: كابيتال قصيرة ومش محتاجة تكون في القاموس
                if x.isOriginal, !capsLock, x.lang == .en, (2...5).contains(part.count), part.allSatisfy(\.isUppercase) {
                    s = max(s, part.count <= 3 ? -8 : -11)
                }
                return sum + s
            }
        }
        // "شكل" الكلمة بعد التحويل بييجي من أحسن قراءة
        let flip = r.flips.map { ($0, score($0)) }.max { $0.1 < $1.1 }.map { (text: $0.0.text, lang: $0.0.lang, score: $0.1) }
        guard let keep = r.keep else { return Token(text: raw, lang: nil, keepScore: 0, flip: nil) }

        if r.isMixed {
            // مثلاً أول حرف نزل قبل ما الكيبورد يتغيّر: "اello". بتتحوّل بس لو كلها على بعض كلمة معروفة
            let split = keep.map(score).reduce(0, +)
            if let flip, flip.score > split + 3, flip.score > -13 {
                return Token(text: raw, lang: nil, isMixed: true, keepScore: split, flip: flip)
            }
            return Token(text: raw, lang: nil, isMixed: true, keepScore: 0, flip: nil)
        }
        guard let lang = keep.first?.lang else {
            // "," لوحدها ممكن تكون "و"، و"÷" ممكن تكون "I"
            return Token(text: raw, lang: nil, keepScore: flip == nil ? 0 : (raw.count == 1 ? -8 : -13), flip: flip)
        }
        return Token(text: raw, lang: lang, keepScore: keep.map(score).max() ?? 0, flip: flip)
    }

    /// كل الكلمات اللي محتاجين رأي القاموس فيها علشان نحكم على الكلمة دي
    static func lookups(for raw: String, converter: LayoutConverter, capsLock: Bool) -> [(String, Lang)] {
        let r = readings(of: raw, converter: converter, capsLock: capsLock)
        return ((r.keep ?? []) + r.flips).flatMap { reading in
            reading.parts.map { (spelling($0, reading.lang), reading.lang) }
        }
    }

    /// القاموس بيعدّي أي حاجة كابيتال أو مخلوطة (بيفتكرها اختصار)، فبنسأله عن الحروف الصغيرة.
    /// إلا لو أول حرف بس كابيتال: Cairo صح وcairo غلط.
    private static func spelling(_ part: String, _ lang: Lang) -> String {
        guard lang == .en else { return part }
        return part.first?.isUppercase == true && part.dropFirst().allSatisfy { !$0.isUppercase } && part.count > 1
            ? part : part.lowercased()
    }

    // MARK: - قراءات الكلمة

    private struct Reading {
        /// الكلمة كاملة بالعلامات
        let text: String
        let lang: Lang
        /// أجزاء الكلمة من غير علامات ("and/or" ← and، or)
        let parts: [String]
        let penalty: Double
        var isOriginal = false
        /// تتقبل بس لو كلمة معروفة
        var mustBeKnown = false
    }

    /// keep: قراءتها زي ما هي (nil: رقم أو رابط، ما نلمسهاش. فاضية: رمز لوحده). flips: طرق تحويلها.
    private static func readings(of raw: String, converter: LayoutConverter, capsLock: Bool)
        -> (keep: [Reading]?, flips: [Reading], isMixed: Bool) {
        let token = LayoutConverter.normalize(raw)
        if token.hasPrefix("-"), token.count <= 3 { return (nil, [], false) } // -T
        let hasArabic = token.unicodeScalars.contains(where: isArabicLetter)
        let hasLatin = token.contains { $0.isASCII && $0.isLetter }

        if !hasArabic && !hasLatin {
            // و (حرف العطف) على زرار الفاصلة، وI بـ Shift على الكيبورد العربي بتكتب ÷
            if token == ",", converter.convert("a,").hasSuffix("و") {
                return ([], [Reading(text: "و", lang: .ar, parts: ["و"], penalty: 0)], false)
            }
            if token.count == 1, !token.allSatisfy(\.isASCII), converter.toEnglish(token) == "I" {
                return ([], [Reading(text: "I", lang: .en, parts: ["i"], penalty: 0)], false)
            }
            // كلمات حروفها كلها رموز على الكيبورد الإنجليزي: ",[,]" = وجود، "[]]" = جدد
            if token.count >= 3, token.allSatisfy({ "[];',./`".contains($0) }), token.contains(where: { "[];'`".contains($0) }),
               var r = read(converter.toArabic(token), .ar) {
                r.mustBeKnown = true
                return ([], [r], false)
            }
            return (nil, [], false)
        }
        let lower = token.lowercased()
        if token.contains(where: \.isNumber) || lower.contains("@") || lower.contains("://")
            || lower.hasPrefix("www.") || token.hasPrefix("#") || token.count > 40 { return (nil, [], false) }

        if hasArabic && hasLatin {
            let parts = splitScripts(token)
            let keep = parts.compactMap { part -> Reading? in
                read(part, part.unicodeScalars.contains(where: isArabicLetter) ? .ar : .en, original: true)
            }
            let flips = converter.englishOptions(token).compactMap { read($0, .en) }
                + [read(converter.toArabic(token), .ar)].compactMap { $0 }
            return (keep, flips, true)
        }

        let source: Lang = hasArabic ? .ar : .en
        let target = source.other
        if token.unicodeScalars.count == 1 || token.count == 1 {
            // حرف لوحده: بس a وI و"لا" (زرار B) ليهم معنى
            let c = target == .ar ? converter.convert(token, capsLock: capsLock) : converter.toEnglish(token).lowercased()
            let keep = Reading(text: token, lang: source, parts: [token], penalty: 0, isOriginal: true)
            let ok = target == .ar ? ["و", "لا"].contains(c) : ["a", "i"].contains(c)
            return ([keep], ok ? [Reading(text: c == "i" ? "I" : c, lang: target, parts: [c], penalty: 0)] : [], false)
        }
        var keep = [read(token, source, original: true) ?? Reading(text: token, lang: source, parts: [token], penalty: -20)]
        var flips: [Reading] = []
        // كلها كابيتال ومن غير Caps Lock: غالباً اختصار (ID) مش كلمة عربي،
        let letters = token.filter(\.isLetter)
        // أو كابيتال في النص (iOS، eGov): كتابة مقصودة
        let deliberateCaps = source == .en && !capsLock && letters.count >= 2 && letters.dropFirst().contains(where: \.isUppercase)
        func add(_ reading: Reading?, extra: Double = 0) {
            let extra = extra + (deliberateCaps ? 3 : 0)
            // "قط" ← r': حرف واحد وعلامة مش كلمة (إلا a وI)
            guard let r = reading, r.parts.joined().count > 1 || ["a", "i"].contains(r.parts.joined().lowercased()), r.text != token, !flips.contains(where: { $0.text == r.text }) else { return }
            flips.append(Reading(text: r.text, lang: r.lang, parts: r.parts, penalty: r.penalty - extra, mustBeKnown: r.mustBeKnown))
        }
        func convert(_ s: String, caps: Bool = capsLock) -> [Reading] {
            let options = target == .ar ? [converter.convert(s, capsLock: caps)] : converter.englishOptions(s)
            return options.enumerated().compactMap { i, option in
                // "لا" = b في العادي، وgh لو طلّعت كلمة معروفة (right)
                read(option, target).map {
                    Reading(text: $0.text, lang: $0.lang, parts: $0.parts, penalty: $0.penalty - (i == 0 ? 0 : 1.5))
                }
            }
        }

        // 1. الكلمة كلها زي الزراير اللي اتداست: "lvpfh" ← مرحبا، "اثممخو" ← hello,
        for r in convert(token) { add(r) }
        // 2. العلامة اللي في الآخر علامة فعلاً (مش حرف في الكيبورد التاني): "hgfdj." ← البيت.
        let marks = Set("?!\"():.,؟،؛;…«»")
        var core = Substring(token), trail = "", lead = ""
        while let l = core.last, marks.contains(l) {
            trail.insert(l, at: trail.startIndex)
            core = core.dropLast()
            guard !core.isEmpty else { break }
            for r in convert(String(core)) {
                // ";" حرف الكاف على الكيبورد العربي، ونادراً ما بتيجي كعلامة في الآخر
                add(Reading(text: r.text + mapMarks(trail, to: target), lang: target, parts: r.parts,
                            penalty: r.penalty - 1.5 * Double(trail.count)), extra: trail.contains(";") ? 5 : 1)
            }
        }
        while let f = core.first, "\"(«".contains(f) { lead.append(f); core = core.dropFirst() }
        if !lead.isEmpty, !core.isEmpty, let r = convert(String(core)).first {
            add(Reading(text: mapMarks(lead, to: target) + r.text + mapMarks(trail, to: target), lang: target, parts: r.parts,
                        penalty: r.penalty - 1.5 * Double(lead.count + trail.count)))
        }
        // 3. Caps Lock كان شغّال: "LVPFH"
        if target == .ar, letters.count >= 2, letters.allSatisfy(\.isUppercase) {
            for r in convert(token.lowercased(), caps: false) { add(r) }
        }
        // 4. "الفهمث" = ال + file: كتب ال وبعدين كلمة إنجليزي من غير ما يغيّر الكيبورد
        if target == .en {
            for prefix in ["وال", "بال", "ال", "لل"] where token.hasPrefix(prefix) && token.count >= prefix.count + 3 {
                for r in convert(String(token.dropFirst(prefix.count))) {
                    add(Reading(text: prefix + r.text, lang: .en, parts: r.parts, penalty: r.penalty - 5, mustBeKnown: true))
                }
                break
            }
        }
        if keep[0].parts.isEmpty { keep = [Reading(text: token, lang: source, parts: [token], penalty: -20, isOriginal: true)] }
        return (keep, flips, false)
    }

    /// بيقسم الكلمة لعلامات وكلام باللغة دي. nil لو فيها حروف من اللغة التانية.
    private static func read(_ text: String, _ lang: Lang, original: Bool = false) -> Reading? {
        var chars = Array(text)
        var penalty = 0.0
        while let f = chars.first, !isLetter(f, lang) {
            // علامة في أول الكلمة: القوس وعلامة التنصيص عاديين، والباقي نادر
            penalty -= "\"'(«-“‘*_[<$".contains(f) ? 1.5 : 7
            chars.removeFirst()
        }
        while let l = chars.last, !isLetter(l, lang) {
            penalty -= ".,!?:;،؟؛…\")'»”’-*_".contains(l) ? 1.2 : ("]>}".contains(l) ? 2.5 : 5)
            chars.removeLast()
        }
        guard !chars.isEmpty else { return nil }
        // e.g.، p.m.، U.S.
        if lang == .en, chars.count >= 3, chars.count % 2 == 1,
           chars.indices.allSatisfy({ $0 % 2 == 0 ? isLetter(chars[$0], .en) : chars[$0] == "." }) {
            return Reading(text: text, lang: lang, parts: [String(chars.filter { $0 != "." })], penalty: penalty,
                           isOriginal: original)
        }

        var parts: [String] = [], part = ""
        for (i, c) in chars.enumerated() {
            if isLetter(c, lang) || (lang == .en && (c == "'" || c == "’")) {
                // حرف كبير في نص الكلمة: iPhone وGitHub عاديين بس نادرين
                if lang == .en, c.isUppercase, i > 0, chars[i - 1].isLowercase { penalty -= 1 }
                part.append(c == "’" ? "'" : c)
            } else if isOtherScript(c, lang) {
                return nil
            } else {
                // رمز في النص: "and/or" و"google.com" عاديين، لكن ";[]" في نص كلمة إنجليزي يبقى كيبورد غلط
                penalty -= "-/_.&+".contains(c) ? 2.5 : 8
                if !part.isEmpty { parts.append(part) }
                part = ""
            }
        }
        if !part.isEmpty { parts.append(part) }
        return parts.isEmpty ? nil : Reading(text: text, lang: lang, parts: parts, penalty: penalty, isOriginal: original)
    }

    // MARK: - Helpers

    /// الحروف والتشكيل (الفواصل العربي ، ؛ ؟ مش حروف)
    private static func isArabicLetter(_ s: Unicode.Scalar) -> Bool {
        (0x0621...0x0652).contains(s.value) || (0x066E...0x06D3).contains(s.value)
    }

    private static func isLetter(_ c: Character, _ lang: Lang) -> Bool {
        lang == .ar ? c.unicodeScalars.allSatisfy(isArabicLetter) : (c.isASCII && c.isLetter)
    }

    private static func isOtherScript(_ c: Character, _ lang: Lang) -> Bool {
        c.isLetter && !isLetter(c, lang)
    }

    /// "مرحباhello" ← ["مرحبا", "hello"]: كل لغة لوحدها
    private static func splitScripts(_ token: String) -> [String] {
        var parts: [String] = [], current = ""
        var currentLang: Lang?
        for ch in token {
            let lang: Lang? = isLetter(ch, .ar) ? .ar : (isLetter(ch, .en) ? .en : nil)
            if let lang, let c = currentLang, lang != c, !current.isEmpty {
                parts.append(current)
                current = ""
            }
            if let lang { currentLang = lang }
            current.append(ch)
        }
        if !current.isEmpty { parts.append(current) }
        return parts
    }

    /// علامات الترقيم حسب اللغة اللي رايحين لها: ? ↔ ؟ ، , ↔ ،
    private static func mapMarks(_ s: String, to lang: Lang) -> String {
        let map: [Character: Character] = lang == .ar ? ["?": "؟", ",": "،", ";": "؛"] : ["؟": "?", "،": ",", "؛": ";"]
        return String(s.map { map[$0] ?? $0 })
    }
}
