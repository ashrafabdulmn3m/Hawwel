import Foundation

/// لغة الكلام المقصودة
nonisolated enum Lang: Int {
    case ar, en
    var other: Lang { self == .ar ? .en : .ar }
    /// كود اللغة في قاموس الماك
    var code: String { self == .ar ? "ar" : "en" }
}

/// بيقيس الكلمة "طبيعية" قد إيه في لغة معيّنة: لوغاريتم احتمالها (رقم سالب، والأقرب للصفر أحسن).
///
/// بيجمع 4 مصادر وياخد أحسنهم:
/// 1. ترتيب الكلمات الشائعة (words-ar.txt / words-en.txt، من الأشيع للأقل): "في" أشيع بكتير من "هس"
/// 2. كلمة شائعة بزوايد عربي: "والمشروع" = و + ال + مشروع، "ملفاتها" = ملفات + ها
/// 3. قاموس الماك: الكلمة صح إملائياً بس مش في القايمة
/// 4. تتابع الحروف (trigrams): "ashraf" مش في القاموس بس شكلها كلمة، و"شساقشب" لأ
///
/// كله في الذاكرة ومن غير أي حاجة بتستنى، فينفع يتنادى وانت بتكتب من أي thread.
nonisolated final class LanguageModel: @unchecked Sendable {
    static let shared: LanguageModel = {
        func load(_ name: String) -> String {
            Bundle.main.url(forResource: name, withExtension: "txt").flatMap { try? String(contentsOf: $0, encoding: .utf8) } ?? ""
        }
        return LanguageModel(arabic: load("words-ar"), english: load("words-en"))
    }()

    private let ar: Model
    private let en: Model
    /// الكلمات اللي آخرها "ى" فعلاً (على، حتى). الباقي ("هى"، "فى") كتابة أقل من "هي" و"في"
    private let alefMaqsura: Set<String>

    init(arabic: String, english: String) {
        alefMaqsura = Set(Self.list(arabic).filter { $0.hasSuffix("ى") }.map { Self.normalize($0, .ar) })
        ar = Model(words: Self.list(arabic).map { Self.normalize($0, .ar) }, alphabet: "ابتثجحخدذرزسشصضطظعغفقكلمنهويةىءؤئ",
                   prefixes: ["ال", "و", "ب", "ل", "وال", "ه", "م"], suffixes: ["ها", "هم", "ه", "ك", "ي", "ين", "ات", "نا"])
        en = Model(words: Self.list(english).map { Self.normalize($0, .en) }, alphabet: "abcdefghijklmnopqrstuvwxyz'",
                   prefixes: ["re", "un"], suffixes: ["s", "ed", "ing", "er", "ly", "ion", "'s"])
    }

    /// valid: رأي قاموس الماك في الكلمة (nil = لسه ما ردّش، فبنكمّل من غيره)
    func score(_ word: String, _ lang: Lang, valid: Bool?) -> Double {
        let w = Self.normalize(word, lang)
        guard !w.isEmpty else { return -30 }
        let model = lang == .ar ? ar : en
        let count = w.count

        let chars = model.charScore(w)
        var best = -5.5 + chars
        if lang == .ar { best -= Self.misplacedLetters(w) * 5 }

        if let listed = model.words[w] { best = max(best, listed) }
        if let affixed = affixed(w, lang) { best = max(best, affixed) }
        if valid == true, count > 1 {
            // القاموس بيقبل اختصارات وكلمات قصيرة ملهاش معنى كتير، فالقصير بناخده بحذر
            let short = count == 2 ? 3.0 : (count == 3 ? 1.5 : 0)
            best = max(best, max(-13.5, -8.5 + 0.3 * chars) - short)
        }
        if lang == .ar, word.hasSuffix("ى"), !alefMaqsura.contains(w) { best -= 1.5 }
        return best
    }

    func isListed(_ word: String, _ lang: Lang) -> Bool {
        (lang == .ar ? ar : en).words[Self.normalize(word, lang)] != nil
    }

    // MARK: - توحيد شكل الكلمة

    /// عربي: من غير تشكيل ولا تطويل، والألفات والهاء/التاء المربوطة في الآخر واحد (الناس بتكتبهم بالطريقتين).
    /// والحرف المتكرر للتطويل بيتقصّر: "هههههه" ← "هه"، "soooo" ← "soo"
    static func normalize(_ word: String, _ lang: Lang) -> String {
        var out: [Character] = []
        for scalar in (lang == .en ? word.lowercased() : word).unicodeScalars {
            var c = Character(scalar)
            if lang == .ar {
                if (0x064B...0x0652).contains(scalar.value) || scalar.value == 0x0640 { continue }
                if "أإآٱ".contains(c) { c = "ا" }
            } else if c == "’" {
                c = "'"
            }
            if out.count >= 2, out[out.count - 1] == c, out[out.count - 2] == c { continue }
            out.append(c)
        }
        if lang == .ar, out.count > 1 {
            if out.last == "ة" { out[out.count - 1] = "ه" }
            if out.last == "ى" { out[out.count - 1] = "ي" }
        }
        return String(out)
    }

    /// ة و ى بييجوا في آخر الكلمة بس. في الكلام المكتوب بالكيبورد الغلط بييجوا في أي حتة (m و n)
    private static func misplacedLetters(_ w: String) -> Double {
        Double(w.dropLast().filter { $0 == "ة" || $0 == "ى" }.count)
    }

    private static func list(_ text: String) -> [String] {
        text.split(whereSeparator: \.isWhitespace).map(String.init)
    }

    // MARK: - الزوايد (و، ال، ب… / ها، هم، ين…)

    private static let arPrefixes = ["", "ال", "و", "ف", "ب", "ل", "ك", "وال", "بال", "فال", "كال", "لل", "ولل", "وب", "ول",
                                     "ه", "ح", "س", "م", "وم", "ي", "ت", "ن", "ا", "بي", "بت", "بن", "هي", "هت", "هن", "سي", "ست", "وي", "وت"]
    private static let arSuffixes = ["", "ه", "ها", "هم", "ك", "كم", "نا", "ي", "ني", "ين", "ون", "ات", "ان", "وا", "و", "ش",
                                     "ته", "تها", "تهم", "تك", "تي", "تنا", "يه", "هاش", "لك", "له", "لي", "لنا", "يها", "ا", "ت"]
    private static let enSuffixes = ["'s", "s", "es", "ed", "d", "ing", "er", "ers", "ly", "y", "ness", "able", "ment"]

    private func affixed(_ w: String, _ lang: Lang) -> Double? {
        var best: Double?
        func consider(_ stem: String, cost: Double) {
            guard let s = (lang == .ar ? ar : en).words[stem] else { return }
            // الأدوات الشائعة (في، من…) مش بتاخد زوايد زي الأسماء: ما نديهاش ميزة إنها شائعة
            best = max(best ?? -100, min(s, -7) - cost)
        }
        if lang == .en {
            for suffix in Self.enSuffixes where w.count >= suffix.count + 3 && w.hasSuffix(suffix) {
                let stem = String(w.dropLast(suffix.count))
                consider(stem, cost: 2.5)
                if suffix != "s", suffix != "'s" { consider(stem + "e", cost: 3) } // making ← make
            }
            return best
        }
        for prefix in Self.arPrefixes where w.hasPrefix(prefix) {
            let rest = w.dropFirst(prefix.count)
            for suffix in Self.arSuffixes where rest.hasSuffix(suffix) && !(prefix.isEmpty && suffix.isEmpty) {
                let stem = String(rest.dropLast(suffix.count))
                guard stem.count >= 3 else { continue }
                consider(stem, cost: (prefix.isEmpty ? 0 : 2) + (suffix.isEmpty ? 0 : 2))
                // ملفاتها ← ملف + ات، شركتنا ← شركه
                if suffix.first == "ت" { consider(stem + "ه", cost: 3) }
            }
        }
        return best
    }

    // MARK: - لغة واحدة

    private struct Model {
        /// لوغاريتم احتمال كل كلمة في القايمة (قانون زيف: الكلمة رقم r احتمالها حوالي ‎0.1/r)
        let words: [String: Double]
        private let index: [Character: Int]
        private let size: Int
        /// لوغاريتم احتمال كل حرف بعد الحرفين اللي قبله
        private let table: [Double]

        init(words list: [String], alphabet: String, prefixes: [String], suffixes: [String]) {
            var words: [String: Double] = [:]
            for w in list where words[w] == nil { words[w] = log(0.11 / (Double(words.count) + 2.7)) }
            self.words = words

            // 0 = أول/آخر الكلمة، 1 = أي حرف مش في الأبجدية
            var index: [Character: Int] = [:]
            for c in alphabet where index[c] == nil { index[c] = index.count + 2 }
            let n = index.count + 2
            var c3 = [Double](repeating: 0, count: n * n * n)
            func add(_ w: String, _ weight: Double) {
                var a = 0, b = 0
                for c in w.map({ index[$0] ?? 1 }) + [0] {
                    c3[(a * n + b) * n + c] += weight
                    (a, b) = (b, c)
                }
            }
            for w in words.keys {
                add(w, 1)
                guard w.count >= 3 else { continue }
                for p in prefixes { add(p + w, 0.15) }
                for s in suffixes { add(w + s, 0.15) }
            }
            // احتمال كل حرف: من حرفين قبله، ولو قليل نرجع لحرف واحد، وبعدين لتكرار الحرف نفسه
            var c2 = [Double](repeating: 0, count: n * n), c1 = [Double](repeating: 0, count: n)
            for a in 0..<n { for b in 0..<n { for c in 0..<n {
                let v = c3[(a * n + b) * n + c]
                c2[b * n + c] += v
                c1[c] += v
            } } }
            let total = c1.reduce(0, +)
            var table = [Double](repeating: 0, count: n * n * n)
            for b in 0..<n {
                let bTotal = c2[(b * n)..<(b * n + n)].reduce(0, +)
                let p2 = (0..<n).map { c -> Double in
                    let p1 = (c1[c] + 0.5) / (total + 0.5 * Double(n))
                    return (c2[b * n + c] + 4 * p1) / (bTotal + 4)
                }
                for a in 0..<n {
                    let row = (a * n + b) * n
                    let abTotal = c3[row..<(row + n)].reduce(0, +)
                    for c in 0..<n { table[row + c] = log((c3[row + c] + 3 * p2[c]) / (abTotal + 3)) }
                }
            }
            self.index = index
            self.size = n
            self.table = table
        }

        func charScore(_ w: String) -> Double {
            var a = 0, b = 0, sum = 0.0
            for ch in w {
                let c = index[ch] ?? 1
                sum += c == 1 ? -9 : table[(a * size + b) * size + c]
                (a, b) = (b, c)
            }
            return sum + table[(a * size + b) * size]
        }
    }
}
