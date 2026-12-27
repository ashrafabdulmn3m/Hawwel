import Foundation

/// قرار التحويل التلقائي: الكلمة اللي لسه مكتوبة تتحوّل ولا لأ (من غير أي كيبورد أو شاشة، علشان نقدر نختبره).
///
/// بنحكم على الكلمة ومعاها الكلمات اللي قبلها على طول. لو الكلمة دي وضّحت إن اللي قبلها كان غلط برضه
/// ("هى فاث" ← in the)، بيتصلّحوا مع بعض.
nonisolated enum AutoPlanner {
    typealias State = MixedFix.State

    /// كلمة خلصت ولسه المؤشر بعدها على طول
    struct Word {
        let text: String
        /// حالة الكلام قبل الكلمة دي
        let before: State?
        /// لو إحنا حوّلناها: كانت مكتوبة إزاي قبل التحويل
        var original: String?
    }

    struct Change: Equatable {
        /// الكلام اللي على الشاشة (الكلمة الحالية واللي قبلها لو هتتصلّح معاها)
        let from: [String]
        let to: [String]
        let toArabic: Bool
    }

    /// أكتر عدد كلمات بنرجعله
    static let maxHistory = 6

    /// change: التبديل لو فيه. state: حالة الكلام بعد الكلمة دي.
    /// keyboardStays: المستخدم مقفّل "غيّر لغة الكيبورد"، يعني الكلمة الجاية هتتكتب غلط برضه.
    static func plan(word: String, history: [Word], state: State?, converter: LayoutConverter, capsLock: Bool,
                     ignored: Set<String>, keyboardStays: Bool = false, speller: Speller = .shared, model: LanguageModel = .shared)
        -> (change: Change?, state: State?) {
        guard !ignored.contains(word) else { return (nil, state) }
        let current = MixedFix.analyze(word, converter: converter, capsLock: capsLock, speller: speller, model: model)
        guard let flip = current.flip else {
            return (nil, current.lang.map { State(lang: $0, wrong: false) } ?? state)
        }
        let tokens = history.map { w -> MixedFix.Token in
            let t = MixedFix.analyze(w.text, converter: converter, capsLock: capsLock, speller: speller, model: model)
            guard w.original != nil || ignored.contains(w.text) else { return t }
            return MixedFix.Token(text: t.text, lang: t.lang, keepScore: t.keepScore,
                                  keyboardStillWrong: w.original != nil && keyboardStays, flip: nil)
        } + [current]

        let start = history.first.map(\.before) ?? state
        let result = MixedFix.decide(tokens, start: start, costs: .typing)
        guard result.flipped.last == true, result.confidence > MixedFix.Costs.typing.margin else {
            // مش هتتحوّل. لو إحنا متأكدين إنها صح، هي اللي بتقول لغة الكلام
            let sure = result.confidence < -1.5
            return (nil, sure ? current.lang.map { State(lang: $0, wrong: false) } ?? state : state)
        }

        // الكلمات اللي قبلها على طول واللي طلعت غلط برضه
        var from = [word], to = [flip.text]
        for i in history.indices.reversed() {
            guard result.flipped[i], let f = tokens[i].flip, f.lang == flip.lang else { break }
            from.insert(history[i].text, at: 0)
            to.insert(f.text, at: 0)
        }
        return (Change(from: from, to: to, toArabic: flip.lang == .ar), State(lang: flip.lang, wrong: keyboardStays))
    }

    /// لغة آخر كام كلمة في الكلام (nil: مش واضح)
    static func language(of text: String) -> Lang? {
        let tail = text.suffix(60)
        let arabic = tail.unicodeScalars.filter { (0x0621...0x064A).contains($0.value) }.count
        let latin = tail.unicodeScalars.filter { $0.isASCII && $0.properties.isAlphabetic }.count
        guard arabic + latin >= 3 else { return nil }
        if Double(arabic) >= Double(arabic + latin) * 0.7 { return .ar }
        if Double(latin) >= Double(arabic + latin) * 0.7 { return .en }
        return nil
    }
}
