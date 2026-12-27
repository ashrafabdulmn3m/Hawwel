import Foundation

/// بيتابع الكلام اللي بيتكتب (الكلمة الحالية، واللي قبلها، والمسح والتعديل) ويقرر إمتى نحوّل.
/// من غير أي كيبورد أو شاشة، علشان نقدر نختبره.
///
/// علشان ما يضايقش وانت بتعدّل:
///   - Backspace بيمسح عادي (ما بيرجّعش التحويل). للتراجع: ⌃K على طول، وحوّل بيتعلّم الكلمة.
///   - لو مسحت كلمة اتحوّلت وكتبتها تاني زي ما كانت، يبقى قاصدها: مش هتتحوّل تاني.
///   - لو المؤشر اتنقل (أسهم، ماوس، اختصار)، ما بنحوّلش غير لما نتأكد إن الكلمة كاملة مش جزء من كلمة.
nonisolated struct TypingTracker {
    typealias Word = AutoPlanner.Word

    /// الكلمة اللي بتتكتب دلوقتي (زي ما ظهرت على الشاشة)
    private(set) var word = ""
    /// الكلمات اللي قبلها على طول (بين كل واحدة والتانية مسافة واحدة، والمؤشر ما اتحرّكش)
    private(set) var history: [Word] = []
    /// لغة الكلام اللي بيتكتب في الخانة دي
    private(set) var state: AutoPlanner.State?
    /// متأكدين إن الكلمة الحالية متابعينها من أولها (بدأت بعد مسافة/Enter إحنا شفناها)
    private(set) var trusted = false
    /// المؤشر اتنقل بالأسهم أو اختصار، يعني ممكن يكون في نص كلام (مش بالماوس في خانة جديدة)
    private var movedInText = false

    /// الكلمة الحالية جاية من تحويل (المستخدم مسح المسافة بعدها): أصلها قبل التحويل
    private var wordOriginal: String?
    /// المستخدم مسح في كلمة حوّلناها: لو كتبها تاني زي ما كانت، يبقى قاصدها
    private var rejected: String?
    /// آخر تحويل: لو المستخدم قلبه بـ ⌃K في خلال نص دقيقة، نتعلّم ما نحوّلهوش تاني
    private var recent: (from: [String], date: Date)?
    /// كلام المستخدم مش عايزه يتحوّل (الأقدم الأول)
    private(set) var ignored: [String]

    init(ignored: [String] = []) { self.ignored = ignored }

    /// محتاجين نعرف اللي مكتوب قبل المؤشر علشان نحكم؟
    var needsFieldText: Bool { !trusted || state == nil }

    // MARK: - الأحداث

    /// المؤشر ممكن يكون اتنقل: نبدأ كلمة جديدة ومش متأكدين هي بتبدأ منين.
    /// keepContext: نفس الخانة (لغة الكلام بتفضل). inText: اتنقل بالأسهم/اختصار (مش ماوس أو برنامج تاني).
    mutating func reset(keepContext: Bool = true, inText: Bool = true) {
        word = ""
        history = []
        wordOriginal = nil
        trusted = false
        movedInText = inText
        if !keepContext {
            state = nil
            rejected = nil
        }
    }

    mutating func type(_ text: String) {
        word.unicodeScalars.append(contentsOf: text.unicodeScalars)
        // رابط أو كلام طويل من غير مسافات
        if word.unicodeScalars.count > 40 { word = ""; history = []; trusted = false; movedInText = true }
    }

    mutating func backspace() {
        guard !word.isEmpty else {
            if let previous = history.popLast() {
                // مسح المسافة: رجعنا لآخر الكلمة اللي قبلها
                word = previous.text
                wordOriginal = previous.original
                state = previous.before
            } else {
                trusted = false // رجعنا لكلام ما شفناهوش وهو بيتكتب
                movedInText = true
            }
            return
        }
        // الماك بيمسح التشكيل لوحده، فبنمسح scalar مش حرف كامل ("اً" = مسحتين)
        word.unicodeScalars.removeLast()
        if let original = wordOriginal {
            rejected = original
            wordOriginal = nil
        }
    }

    /// الكلمة خلصت بمسافة أو Enter أو Tab. بيرجّع التبديل المطلوب (لو فيه).
    /// textBefore: اللي مكتوب في الخانة قبل ما الكلمة تبدأ (أو بعد أول كام حرف منها)، nil لو مش معروف.
    mutating func finish(isSpace: Bool, enabled: Bool, converter: LayoutConverter, capsLock: Bool, keyboardStays: Bool,
                         textBefore: String?, speller: Speller = .shared) -> AutoPlanner.Change? {
        let done = Word(text: word, before: state, original: wordOriginal)
        let change = enabled && !word.isEmpty
            ? decide(converter: converter, capsLock: capsLock, keyboardStays: keyboardStays, textBefore: textBefore, speller: speller)
            : nil

        if !isSpace || word.isEmpty {
            history = [] // سطر جديد أو مسافتين ورا بعض: مش هنرجع للي قبل كده
        } else if let change {
            history.removeLast(min(history.count, change.from.count - 1))
            history += zip(change.from, change.to).map { Word(text: $1, before: done.before, original: $0) }
        } else if trusted {
            history.append(done)
        } else {
            history = []
        }
        history = Array(history.suffix(AutoPlanner.maxHistory))
        word = ""
        wordOriginal = nil
        trusted = true // الكلمة الجاية بتبدأ بعد الزرار ده على طول
        movedInText = false
        return change
    }

    private mutating func decide(converter: LayoutConverter, capsLock: Bool, keyboardStays: Bool, textBefore: String?,
                                 speller: Speller) -> AutoPlanner.Change? {
        let retyped = rejected == word
        rejected = nil
        guard wordOriginal == nil else { return nil } // إحنا اللي كاتبينها
        // مسح الكلمة اللي حوّلناها وكتبها تاني زي ما كانت: قاصدها، ومش هنحوّلها تاني
        if retyped { learn([word]); return nil }

        if !trusted {
            // المؤشر اتنقل: نتأكد إن الكلمة كاملة، مش آخر جزء من كلمة موجودة
            if let textBefore {
                // ممكن أول كام حرف من الكلمة نفسها يكونوا وصلوا الخانة
                let last = textBefore.unicodeScalars.reversed().prefix { !$0.properties.isWhitespace }.reversed()
                guard word.unicodeScalars.starts(with: last) else { return nil }
                trusted = true
            } else if movedInText {
                return nil
            }
        }
        var start = state
        if start == nil, let textBefore,
           let space = textBefore.unicodeScalars.lastIndex(where: \.properties.isWhitespace) {
            start = AutoPlanner.language(of: String(textBefore.unicodeScalars[..<space])).map { .init(lang: $0, wrong: false) }
        }
        let plan = AutoPlanner.plan(word: word, history: trusted ? history : [], state: start, converter: converter,
                                    capsLock: capsLock, ignored: Set(ignored), keyboardStays: keyboardStays, speller: speller)
        state = plan.state
        if let change = plan.change { recent = (change.from, Date()) }
        return plan.change
    }

    // MARK: - التعلّم

    /// المستخدم قلب الكلام بـ ⌃K: لو قلب حاجة إحنا لسه محوّلينها، يبقى مش عايزها تتحوّل
    mutating func manualFlip(result: String) {
        guard let r = recent, Date().timeIntervalSince(r.date) < 30 else { return }
        let undone = result.split(whereSeparator: \.isWhitespace).map(String.init).filter { r.from.contains($0) }
        guard !undone.isEmpty else { return }
        learn(undone)
        recent = nil
        state = nil
    }

    private mutating func learn(_ words: [String]) {
        ignored = (ignored.filter { !words.contains($0) } + words).suffix(500)
    }
}
