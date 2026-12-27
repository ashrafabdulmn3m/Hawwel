import AppKit

/// قاموس الماك، بس من غير ما يعطّل الكتابة.
///
/// NSSpellChecker بيشتغل على الـ main thread وبيكلّم خدمة تانية في الماك، وأحياناً بيتأخر.
/// فبنسأله بدري (وانت لسه بتكتب الكلمة) وبنحفظ الرد، ولما تخلّص الكلمة بنلاقي الرد جاهز.
/// ولو اتأخر، بنكمّل من غيره: LanguageModel بيقدر يحكم لوحده.
nonisolated final class Speller: @unchecked Sendable {
    static let shared = Speller()

    private let lock = NSCondition()
    private var cache: [String: Bool] = [:]
    private var pending: Set<String> = []

    private func key(_ word: String, _ lang: Lang) -> String { lang.code + word }

    /// رأي القاموس. على الـ main thread بيرد على طول، وعلى أي thread تاني بيرجّع اللي محفوظ بس (nil = لسه).
    func isValid(_ word: String, _ lang: Lang) -> Bool? {
        let k = key(word, lang)
        lock.lock()
        let known = cache[k]
        lock.unlock()
        if let known { return known }
        guard Thread.isMainThread else { return nil }
        let valid = Self.check(word, lang)
        store(k, valid)
        return valid
    }

    /// بيسأل عن الكلمات دي في الخلفية
    func prefetch(_ words: [(String, Lang)]) {
        lock.lock()
        let new = words.filter { cache[key($0.0, $0.1)] == nil && !pending.contains(key($0.0, $0.1)) }
        for w in new { pending.insert(key(w.0, w.1)) }
        lock.unlock()
        guard !new.isEmpty else { return }
        DispatchQueue.main.async {
            for w in new { self.store(self.key(w.0, w.1), Self.check(w.0, w.1)) }
        }
    }

    /// بيستنى ردود الكلمات دي، بس لحد المهلة بالكتير
    func wait(for words: [(String, Lang)], until deadline: Date) {
        let keys = words.map { key($0.0, $0.1) }
        lock.lock()
        while keys.contains(where: { cache[$0] == nil }), lock.wait(until: deadline) {}
        lock.unlock()
    }

    private func store(_ k: String, _ valid: Bool) {
        lock.lock()
        if cache.count > 20_000 { cache.removeAll() }
        cache[k] = valid
        pending.remove(k)
        lock.broadcast()
        lock.unlock()
    }

    private static func check(_ word: String, _ lang: Lang) -> Bool {
        // كلمة إنجليزي من غير ولا حرف متحرك: القاموس بيفتكرها اختصار ويعدّيها
        if lang == .en, !word.lowercased().contains(where: { "aeiouy".contains($0) }) { return false }
        return MainActor.assumeIsolated {
            NSSpellChecker.shared.checkSpelling(of: word, startingAt: 0, language: lang.code, wrap: false,
                                                inSpellDocumentWithTag: 0, wordCount: nil).location == NSNotFound
        }
    }
}
