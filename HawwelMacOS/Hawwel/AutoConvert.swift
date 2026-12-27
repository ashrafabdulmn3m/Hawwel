import AppKit
import Carbon

/// (بيتا) التحويل التلقائي وانت بتكتب.
///
/// بنسمع الزراير اللي المستخدم بيكتبها (CGEventTap، بنفس إذن Accessibility)، و TypingTracker بيجمّع الكلمة الحالية.
/// لما يدوس مسافة أو Enter أو Tab، AutoPlanner بيحكم عليها، ولو غلط بتتصلّح (والكيبورد يتغيّر، لو الإعداد ده شغّال).
///
/// التبديل بيتبعت قبل المسافة/Enter نفسها في نفس مكانها (tapPostEvent)، فحتى لو بتكتب بسرعة
/// أو Enter بتبعت الرسالة، الكلام بيوصل مصلّح وبالترتيب.
/// خانات الباسورد الماك نفسه بيمنع أي برنامج يشوف الزراير فيها.
///
/// علشان الكتابة ما تعلّقش أبداً: كل ضغطة على الكيبورد بتعدّي علينا الأول، فـ:
///   - السمع على thread لوحده (KeyListener)، فلو واجهة حوّل أو الـ clipboard مشغولين الكيبورد مش بيتأثر.
///   - القاموس والكلام اللي في الخانة بيتسألوا في الخلفية وانت لسه بتكتب الكلمة.
///   - آخر الكلمة بنستنى الردود دي 30 مللي ثانية بالكتير، وبعدها بنحكم من غيرها.
final class AutoConvert {
    /// برامج الكود والترمينال: الكلام فيها أوامر وأسماء متغيرات، مش كلام عادي
    private static let excludedApps: Set<String> = [
        "com.apple.Terminal", "com.googlecode.iterm2", "dev.warp.Warp-Stable", "com.mitchellh.ghostty",
        "net.kovidgoyal.kitty", "io.alacritty", "com.github.wez.wezterm", "co.zeit.hyper",
        "com.apple.dt.Xcode", "com.microsoft.VSCode", "com.microsoft.VSCodeInsiders",
        "com.todesktop.230313mzl4w4u92", "com.exafunction.windsurf", "dev.zed.Zed",
        "com.sublimetext.4", "com.panic.Nova", "com.barebones.bbedit",
    ]
    private static let excludedPrefixes = ["com.jetbrains."]
    fileprivate nonisolated static let ignoredKey = "autoConvertIgnored"
    /// علامة على الضغطات اللي حوّل بيبعتها، علشان ما نعدّهاش كأن المستخدم كتبها
    nonisolated static let eventTag: Int64 = 0x4857_5731

    private let stats: Stats
    private var listener: KeyListener?

    init(stats: Stats) {
        self.stats = stats
        NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main
        ) { [weak self] _ in MainActor.assumeIsolated { self?.updateEnvironment(appChanged: true) } }
        // المستخدم فعّل أو شال كيبورد، أو غيّر لغة الكيبورد
        for name in [kTISNotifyEnabledKeyboardInputSourcesChanged, kTISNotifySelectedKeyboardInputSourceChanged] {
            DistributedNotificationCenter.default().addObserver(
                forName: Notification.Name(name! as String), object: nil, queue: .main
            ) { [weak self] _ in MainActor.assumeIsolated { self?.updateEnvironment(appChanged: false) } }
        }
    }

    @discardableResult
    func start() -> Bool {
        if listener != nil { return true }
        guard AXIsProcessTrusted() else { return false }
        let listener = KeyListener { [weak self] change, app in
            guard let self else { return }
            if let app { self.stats.record(chars: change.from.joined(separator: " ").count, toArabic: change.toArabic, app: app) }
            if UserDefaults.standard.bool(forKey: Prefs.playSound) { ConvertSound.play() }
        }
        guard listener.start() else { return false }
        self.listener = listener
        updateEnvironment(appChanged: true)
        // أول مرة القاموس والقوايم بيتحمّلوا بياخدوا وقت: نحمّلهم دلوقتي مش وانت بتكتب
        Speller.shared.prefetch([("hello", .en), ("مرحبا", .ar)])
        DispatchQueue.global(qos: .userInitiated).async { _ = LanguageModel.shared }
        return true
    }

    func stop() {
        listener?.stop()
        listener = nil
    }

    /// المستخدم قلب الكلام بـ ⌃K (Engine بيبلّغنا)
    func noteManualFlip(result: String) {
        listener?.perform { $0.manualFlip(result: result) }
    }

    /// الـ APIs دي لازم تتنادى على الـ main thread، فبنجهّز ردودها بدري وبنبعتها للـ listener
    private func updateEnvironment(appChanged: Bool) {
        guard let listener else { return }
        let front = NSWorkspace.shared.frontmostApplication
        let id = front?.bundleIdentifier ?? ""
        let excluded = Self.excludedApps.contains(id) || Self.excludedPrefixes.contains { id.hasPrefix($0) }
        // كيبورد بيركّب الحروف (ياباني، صيني…): اللي على الشاشة غير اللي بيتكتب
        let composing = LayoutConverter.currentInputSourceID().map { !$0.contains("keylayout") } ?? false
        listener.setEnvironment(.init(converter: LayoutConverter(), enabled: !excluded && !composing,
                                      appName: id == Bundle.main.bundleIdentifier ? nil : front?.localizedName ?? ""),
                                appChanged: appChanged)
    }
}

/// بيسمع الكيبورد على thread لوحده. كل المتغيرات (ما عدا اللي متعلّم عليه) بتتلمس من الـ thread ده بس.
private nonisolated final class KeyListener: @unchecked Sendable {
    struct Environment {
        let converter: LayoutConverter?
        let enabled: Bool
        /// nil: حوّل نفسه (كارت "جرّب هنا")، فما بنحسبوش في الإحصائيات
        let appName: String?
    }

    /// أقصى وقت الكيبورد يستنى فيه القاموس أو البرنامج التاني
    private static let patience: TimeInterval = 0.03

    // بيتكتبوا في start() مرة واحدة قبل ما الـ thread يبدأ
    private var tap: CFMachPort?
    private var runLoop: CFRunLoop?

    private var tracker = TypingTracker(ignored: UserDefaults.standard.stringArray(forKey: AutoConvert.ignoredKey) ?? [])
    private var environment = Environment(converter: nil, enabled: false, appName: nil)
    private var probe: FieldProbe?
    private let onConvert: @MainActor (AutoPlanner.Change, String?) -> Void

    init(onConvert: @escaping @MainActor (AutoPlanner.Change, String?) -> Void) { self.onConvert = onConvert }

    // MARK: - من الـ main thread

    func start() -> Bool {
        let mask = (1 << CGEventType.keyDown.rawValue) | (1 << CGEventType.leftMouseDown.rawValue)
            | (1 << CGEventType.rightMouseDown.rawValue) | (1 << CGEventType.otherMouseDown.rawValue)
        let callback: CGEventTapCallBack = { proxy, type, event, refcon in
            guard let refcon else { return Unmanaged.passUnretained(event) }
            Unmanaged<KeyListener>.fromOpaque(refcon).takeUnretainedValue().handle(proxy, type, event)
            return Unmanaged.passUnretained(event)
        }
        guard let tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap,
                                          options: .defaultTap, eventsOfInterest: CGEventMask(mask),
                                          callback: callback,
                                          userInfo: Unmanaged.passUnretained(self).toOpaque()) else { return false }
        self.tap = tap
        let ready = DispatchSemaphore(value: 0)
        // الـ thread ماسك self لحد ما يخلص، فالـ callback دايماً بيلاقيه موجود
        let thread = Thread { [self] in
            runLoop = CFRunLoopGetCurrent()
            CFRunLoopAddSource(runLoop, CFMachPortCreateRunLoopSource(nil, self.tap, 0), .commonModes)
            if let tap = self.tap { CGEvent.tapEnable(tap: tap, enable: true) }
            ready.signal()
            CFRunLoopRun()
        }
        thread.name = "Hawwel keyboard"
        thread.qualityOfService = .userInteractive
        thread.start()
        ready.wait()
        return true
    }

    func stop() {
        guard let tap, let runLoop else { return }
        CGEvent.tapEnable(tap: tap, enable: false)
        // الإلغاء من نفس الـ thread، علشان ما يحصلش وهو في نص ضغطة
        CFRunLoopPerformBlock(runLoop, CFRunLoopMode.commonModes.rawValue) {
            if let tap = self.tap { CFMachPortInvalidate(tap) }
            CFRunLoopStop(CFRunLoopGetCurrent())
        }
        CFRunLoopWakeUp(runLoop)
    }

    func setEnvironment(_ new: Environment, appChanged: Bool) {
        onThread {
            self.environment = new
            if appChanged { self.tracker.reset(keepContext: false, inText: false) }
        }
    }

    func perform(_ change: @escaping (inout TypingTracker) -> Void) {
        onThread {
            change(&self.tracker)
            self.saveIgnored()
        }
    }

    private func onThread(_ block: @escaping () -> Void) {
        guard let runLoop else { return }
        CFRunLoopPerformBlock(runLoop, CFRunLoopMode.commonModes.rawValue, block)
        CFRunLoopWakeUp(runLoop)
    }

    // MARK: - الزراير

    private func handle(_ proxy: CGEventTapProxy, _ type: CGEventType, _ event: CGEvent) {
        // الماك وقّف السمع: فاتتنا ضغطات، فمش عارفين الكلمة الحالية إيه. نشغّله ونبدأ من جديد
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            tracker.reset()
            if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
            return
        }
        if event.getIntegerValueField(.eventSourceUserData) == AutoConvert.eventTag { return }
        guard type == .keyDown else { return tracker.reset(keepContext: false, inText: false) } // ضغطة ماوس

        let flags = event.flags
        // اختصارات (⌘ / ⌃ / ⌥): ممكن تحرّك المؤشر أو تلصق كلام
        guard flags.isDisjoint(with: [.maskCommand, .maskControl, .maskAlternate]) else { return tracker.reset() }

        let code = event.getIntegerValueField(.keyboardEventKeycode)
        switch code {
        case 51: // Backspace: بيمسح عادي، وإحنا بنتابع
            tracker.backspace()
        case 49, 36, 76, 48: // Space / Enter / Tab: الكلمة خلصت
            finishWord(isSpace: code == 49, capsLock: flags.contains(.maskAlphaShift), proxy: proxy)
        case 53, 117, 115, 119, 116, 121, 123, 124, 125, 126:
            tracker.reset() // Esc / Delete / Home / End / Page / الأسهم
        default:
            let typed = Self.characters(of: event)
            guard !typed.isEmpty, typed.unicodeScalars.allSatisfy({ (32..<0xF700).contains($0.value) && $0.value != 127 }) else {
                return tracker.reset()
            }
            let isFirst = tracker.word.isEmpty
            tracker.type(typed)
            guard environment.enabled, let converter = environment.converter else { return }
            if isFirst { probe = tracker.needsFieldText ? FieldProbe.start() : nil }
            Speller.shared.prefetch(MixedFix.lookups(for: tracker.word, converter: converter,
                                                     capsLock: flags.contains(.maskAlphaShift)))
        }
    }

    // MARK: - التحويل

    /// بيحوّل الكلمة الحالية (ومعاها اللي قبلها لو لازم)، والزرار اللي خلّص الكلمة بيوصل بعدها
    private func finishWord(isSpace: Bool, capsLock: Bool, proxy: CGEventTapProxy) {
        guard let converter = environment.converter else { return tracker.reset() }
        let switchKeyboard = UserDefaults.standard.bool(forKey: Prefs.switchKeyboard)
        var textBefore: String?
        if environment.enabled, !tracker.word.isEmpty {
            let deadline = Date().addingTimeInterval(Self.patience)
            Speller.shared.wait(for: MixedFix.lookups(for: tracker.word, converter: converter, capsLock: capsLock), until: deadline)
            if tracker.needsFieldText { textBefore = probe?.result(until: deadline) }
        }
        probe = nil

        let learned = tracker.ignored.count
        let change = tracker.finish(isSpace: isSpace, enabled: environment.enabled, converter: converter, capsLock: capsLock,
                                    keyboardStays: !switchKeyboard, textBefore: textBefore)
        if tracker.ignored.count != learned { saveIgnored() }
        guard let change else { return }

        replace(change.from.joined(separator: " "), with: change.to.joined(separator: " "), converter: converter, proxy: proxy)
        let app = environment.appName, onConvert = onConvert
        let switched = DispatchSemaphore(value: 0)
        DispatchQueue.main.async {
            if switchKeyboard {
                LayoutConverter.selectInputSource(id: change.toArabic ? converter.layoutIDs.ar : converter.layoutIDs.en)
            }
            switched.signal()
            onConvert(change, app)
        }
        // نستنى الكيبورد يتغيّر قبل ما الحرف اللي بعد المسافة يتكتب (بس مش أكتر من المهلة)
        if switchKeyboard { _ = switched.wait(timeout: .now() + Self.patience) }
    }

    private func saveIgnored() {
        UserDefaults.standard.set(tracker.ignored, forKey: AutoConvert.ignoredKey)
    }

    /// بيمسح القديم بـ Backspace وبيكتب الجديد حرف حرف (بالزرار الحقيقي، علشان برامج Adobe).
    /// tapPostEvent: الضغطات دي بتدخل مكان الضغطة الحالية بالظبط، قبلها وقبل أي حاجة المستخدم كتبها بعدها.
    private func replace(_ old: String, with text: String, converter: LayoutConverter, proxy: CGEventTapProxy) {
        let src = CGEventSource(stateID: .privateState)
        func post(_ key: CGKeyCode, shift: Bool = false, unicode: [UniChar]? = nil) {
            for down in [true, false] {
                guard let e = CGEvent(keyboardEventSource: src, virtualKey: key, keyDown: down) else { continue }
                e.flags = shift ? .maskShift : []
                if let unicode { e.keyboardSetUnicodeString(stringLength: unicode.count, unicodeString: unicode) }
                e.setIntegerValueField(.eventSourceUserData, value: AutoConvert.eventTag)
                e.tapPostEvent(proxy)
            }
        }
        // الماك بيمسح التشكيل لوحده: عدد المسحات = عدد الـ scalars مش الحروف
        for _ in old.unicodeScalars { post(51) }
        for scalar in text.unicodeScalars {
            let s = String(scalar)
            let key = converter.key(for: s)
            post(key?.code ?? 0, shift: key?.shift == true, unicode: Array(s.utf16))
        }
    }

    private static func characters(of event: CGEvent) -> String {
        var length = 0
        var buf = [UniChar](repeating: 0, count: 8)
        event.keyboardGetUnicodeString(maxStringLength: buf.count, actualStringLength: &length, unicodeString: &buf)
        return String(utf16CodeUnits: buf, count: length)
    }
}

/// بيقرا اللي مكتوب قبل المؤشر في الخلفية مع أول حرف في الكلمة، علشان يكون جاهز لما الكلمة تخلص.
private nonisolated final class FieldProbe: @unchecked Sendable {
    private static let queue = DispatchQueue(label: "Hawwel field text", qos: .userInitiated)
    /// سؤال واحد بس في نفس الوقت
    private static let slot = DispatchSemaphore(value: 1)

    private let done = DispatchSemaphore(value: 0)
    private var text: String?

    /// nil لو السؤال اللي قبله لسه مستني برنامج معلّق: ما نكوّمش أسئلة ورا بعض
    static func start() -> FieldProbe? {
        guard slot.wait(timeout: .now()) == .success else { return nil }
        let probe = FieldProbe()
        queue.async {
            probe.text = LastWord.textBeforeCursor(maxLength: 200)
            slot.signal()
            probe.done.signal()
        }
        return probe
    }

    func result(until deadline: Date) -> String? {
        done.wait(timeout: .now() + max(0, deadline.timeIntervalSinceNow)) == .success ? text : nil
    }
}
