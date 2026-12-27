using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Hawwel;

/// <summary>
/// (بيتا) التحويل التلقائي وانت بتكتب: بعد كل كلمة (مسافة أو Enter أو Tab) بنشوف هل اتكتبت بالكيبورد الغلط،
/// ولو أيوه بنحوّلها قبل ما المسافة توصل للبرنامج. زي AutoConvert.swift.
///
/// الخصوصية: آخر كام كلمة في الذاكرة بس علشان نقارن بيهم. مفيش حاجة بتتحفظ غير الكلمات اللي المستخدم
/// تراجع عن تحويلها، ومفيش حاجة بتتبعت.
/// ويندوز (عكس الماك) بيوصّل ضغطات خانات الباسورد للي بيسمع الكيبورد، فبنسأل عن كل خانة قبل ما نحوّل فيها،
/// ولو باسورد أو مش متأكدين بنمسح اللي اتكتب من الذاكرة ونبطّل نتابع.
/// </summary>
public sealed class AutoConvert
{
    private readonly Settings _settings;
    private readonly Action<AutoPlanner.Change, string?> _onConvert;
    private KeyboardListener? _listener;

    /// <summary>onConvert: بيتنادى على الـ UI thread بعد كل تحويل، ومعاه اسم البرنامج (الـ process).</summary>
    public AutoConvert(Settings settings, Action<AutoPlanner.Change, string?> onConvert)
    {
        _settings = settings;
        _onConvert = onConvert;
    }

    public bool Start()
    {
        if (_listener != null) return true;
        var ui = Dispatcher.CurrentDispatcher;
        var listener = new KeyboardListener(_settings,
            (change, process) => ui.BeginInvoke(new Action(() => _onConvert(change, process))));
        if (!listener.Start()) return false;
        _listener = listener;
        // أول مرة القاموس والقوايم بيتحمّلوا بياخدوا وقت: نحمّلهم دلوقتي مش وانت بتكتب
        Speller.Shared.Prefetch(new[] { ("hello", Lang.En), ("مرحبا", Lang.Ar) });
        return true;
    }

    public void Stop()
    {
        _listener?.Stop();
        _listener = null;
    }

    /// <summary>المستخدم قلب الكلام بالاختصار (Engine بيبلّغنا)</summary>
    public void NoteManualFlip(string result) => _listener?.NoteManualFlip(result);
}

/// <summary>
/// بيسمع الكيبورد على thread لوحده (WH_KEYBOARD_LL). ويندوز بيستنى رد الـ hook قبل ما الحرف يوصل للبرنامج،
/// فأي حاجة ممكن تتأخر (القاموس، سؤال البرنامج عن الخانة) بتحصل في الخلفية، والانتظار في آخر الكلمة بس وليه حد أقصى.
/// كل المتغيرات (ما عدا اللي متعلّم عليه) بتتلمس من الـ thread ده بس.
/// </summary>
internal sealed class KeyboardListener
{
    /// <summary>أقصى وقت الكيبورد يستنى فيه القاموس أو البرنامج التاني</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(30);

    /// <summary>
    /// لو اتأخرنا أكتر من كده ممكن ويندوز يكون زهق ووصّل المسافة للبرنامج (المهلة الافتراضية 300ms)،
    /// وساعتها المسح هيمسح حروف غلط: نسيب الكلمة زي ما هي.
    /// </summary>
    private const int TooLate = 150;

    private const uint CheckHookEvery = 15_000;

    // بيتكتبوا مرة واحدة
    private readonly Settings _settings;
    private readonly Action<AutoPlanner.Change, string?> _onConvert;
    private readonly Native.HookProc _proc; // لازم يفضل محفوظ: ويندوز بيناديه من برّه .NET
    private readonly ConcurrentQueue<Action> _commands = new(); // من أي thread
    private uint _threadId;

    private readonly TypingTracker _tracker = new(LearnedWords.Load());
    private readonly byte[] _keyState = new byte[256];
    private readonly byte[] _rawInput = new byte[128];
    private readonly System.Text.StringBuilder _chars = new(8);
    private IntPtr _hook, _window;

    private LayoutConverter? _converter;
    private IntPtr[] _layouts = Array.Empty<IntPtr>();
    private bool _loadingLayouts;

    private IntPtr _focus;
    private string? _process;
    private bool _excluded = true;

    /// <summary>السؤال عن الخانة بتاعة الكلمة الحالية</summary>
    private FieldProbe? _probe;
    /// <summary>خانة باسورد أو مش معروفة: ما نحفظش ولا حرف لحد ما الكلمة تخلص أو المؤشر يتنقل</summary>
    private bool _blocked;
    /// <summary>طلبنا من البرنامج يغيّر لغة الكيبورد ولسه ما اتأكدناش إنه غيّرها</summary>
    private IntPtr _expectedLayout;

    public KeyboardListener(Settings settings, Action<AutoPlanner.Change, string?> onConvert)
    {
        _settings = settings;
        _onConvert = onConvert;
        _proc = OnHook;
    }

    // ---- من أي thread ----

    public bool Start()
    {
        using var ready = new ManualResetEventSlim();
        bool ok = false;
        var thread = new Thread(() =>
        {
            _threadId = Native.GetCurrentThreadId();
            Native.PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // بيعمل طابور الرسايل
            ok = Install();
            ready.Set();
            if (ok) Loop();
        }) { IsBackground = true, Name = "Hawwel keyboard", Priority = ThreadPriority.Highest };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        ready.Wait();
        return ok;
    }

    public void Stop() => Native.PostThreadMessage(_threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);

    public void NoteManualFlip(string result) => Post(() =>
    {
        if (_tracker.ManualFlip(result)) LearnedWords.Save(_tracker.Ignored);
    });

    private void Post(Action command)
    {
        _commands.Enqueue(command);
        Native.PostThreadMessage(_threadId, Native.WM_APP, IntPtr.Zero, IntPtr.Zero);
    }

    // ---- الـ thread ----

    private bool Install()
    {
        var hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) return false;
        var old = _hook;
        _hook = hook;
        if (old != IntPtr.Zero) Native.UnhookWindowsHookEx(old);
        return true;
    }

    private void Loop()
    {
        // نافذة مخفية (HWND_MESSAGE) بيوصلها إن فيه ضغطة ماوس أو لمس
        _window = Native.CreateWindowEx(0, "Static", null, 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_window != IntPtr.Zero) Native.WatchPointers(_window);
        Native.SetTimer(IntPtr.Zero, UIntPtr.Zero, CheckHookEvery, IntPtr.Zero);
        RefreshLayouts();

        while (Native.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            switch (msg.message)
            {
                case Native.WM_INPUT:
                    if (Native.IsPointerPress(msg.lParam, _rawInput)) Reset(keepContext: false, inText: false);
                    Native.DispatchMessage(ref msg); // بينضّف بيانات الحدث
                    break;
                case Native.WM_APP:
                    while (_commands.TryDequeue(out var command))
                    {
                        try { command(); }
                        catch { Reset(keepContext: false); }
                    }
                    break;
                case Native.WM_TIMER:
                    // لو الـ hook اتأخر مرة ويندوز بيشيله من غير ما يقول، فبنركّبه تاني كل شوية والمستخدم مش بيكتب
                    if (Native.IdleMilliseconds() > 1000) Install();
                    RefreshLayouts();
                    break;
                default:
                    Native.DispatchMessage(ref msg);
                    break;
            }
        }

        Native.UnhookWindowsHookEx(_hook);
        if (_window != IntPtr.Zero)
        {
            Native.WatchPointers(IntPtr.Zero);
            Native.DestroyWindow(_window);
        }
    }

    /// <summary>بيبني جدول التحويل في الخلفية لو كيبوردات المستخدم اتغيّرت</summary>
    private void RefreshLayouts()
    {
        if (_loadingLayouts || (_converter != null && _layouts.AsSpan().SequenceEqual(Native.InstalledLayouts()))) return;
        _loadingLayouts = true;
        Task.Run(() =>
        {
            LayoutConverter? converter = null;
            try
            {
                converter = LayoutConverter.TryCreate();
                if (converter != null) WarmUp(converter);
            }
            catch { }
            var layouts = Native.InstalledLayouts(); // بعد التحميل: TryCreate ممكن يضيف كيبورد
            Post(() =>
            {
                _loadingLayouts = false;
                _layouts = layouts;
                _converter = converter;
                Reset(keepContext: false, inText: true);
            });
        });
    }

    /// <summary>أول تحويل بيبقى بطيء (تحميل القوايم وتجهيز الكود): نعمله على الفاضي مش وانت بتكتب</summary>
    private static void WarmUp(LayoutConverter converter)
    {
        var tracker = new TypingTracker();
        foreach (var word in new[] { "hello", "hgsghl", "اثممخ" })
        {
            tracker.Type(word);
            tracker.Finish(true, true, converter, false, false, "");
        }
    }

    private void Reset(bool keepContext = true, bool inText = true)
    {
        _tracker.Reset(keepContext, inText);
        _probe = null;
        _blocked = false;
    }

    // ---- الزراير ----

    private IntPtr OnHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            // ضغطاتنا إحنا: SendInput بينادي الـ hook ده وهو لسه شغّال، فلازم الفحص ده يبقى أول حاجة
            if (key.dwExtraInfo != Native.Tag && (int)wParam is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN)
            {
                try
                {
                    if (OnKeyDown(key)) return 1; // الزرار اتبعت مع التحويل خلاص
                }
                catch { Reset(keepContext: false); } // مهما حصل، الكيبورد لازم يفضل شغّال
            }
        }
        return Native.CallNextHookEx(_hook, code, wParam, lParam);
    }

    /// <summary>بيرجّع true لو حوّلنا الكلمة وبعتنا الزرار بنفسنا (فالأصلي ما يوصلش).</summary>
    private bool OnKeyDown(in Native.KBDLLHOOKSTRUCT key)
    {
        var watch = Stopwatch.StartNew();
        uint vk = key.vkCode;
        // Shift / Ctrl / Alt / Win / Caps Lock / Num Lock / Scroll Lock، وزراير الصوت: لوحدها ما بتغيّرش الكلام
        if (vk is >= 0x10 and <= 0x12 or 0x14 or 0x5B or 0x5C or >= 0x90 and <= 0x91 or >= 0xA0 and <= 0xA5 or >= 0xAD and <= 0xB3)
            return false;

        var focus = Native.FocusedWindow();
        if (focus != _focus) FocusChanged(focus);
        if (_excluded || _converter == null) return false;

        bool win = Native.IsDown(Native.VK_LWIN) || Native.IsDown(Native.VK_RWIN);
        if (win && vk == Native.VK_SPACE) return false; // تغيير لغة الكيبورد
        // اختصارات: ممكن تحرّك المؤشر أو تلصق كلام
        if (win || Native.IsDown(Native.VK_CONTROL) || Native.IsDown(Native.VK_MENU)) { Reset(); return false; }

        switch (vk)
        {
            case Native.VK_BACK: // بيمسح عادي، وإحنا بنتابع
                if (_blocked) return false;
                _tracker.Backspace();
                if (_tracker.Word.Length == 0) _probe = null; else CheckField();
                return false;
            case Native.VK_SPACE or Native.VK_RETURN or Native.VK_TAB: // الكلمة خلصت
                return FinishWord(key, watch);
            case 0x1B or >= 0x21 and <= 0x28 or 0x2D or 0x2E: // Esc / Page / End / Home / الأسهم / Insert / Delete
                Reset();
                return false;
        }

        if (_blocked) return false;
        var typed = Typed(key);
        if (typed == null) { Reset(); return false; }
        _tracker.Type(typed);
        if (_tracker.Word.Length == 0) { _probe = null; return false; } // كلام طويل من غير مسافات
        CheckField();
        return false;
    }

    private void FocusChanged(IntPtr focus)
    {
        _focus = focus;
        _process = Native.ProcessNameOf(focus);
        _excluded = FieldRules.IsExcluded(_process);
        _expectedLayout = IntPtr.Zero;
        Reset(keepContext: false, inText: false);
    }

    /// <summary>الحرف اللي الزرار ده بيكتبه. null لو مش حرف عادي أو الكيبورد لغة تانية.</summary>
    private string? Typed(in Native.KBDLLHOOKSTRUCT key)
    {
        var layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(_focus, out _));
        if (_expectedLayout != IntPtr.Zero)
        {
            // غيّرنا لغة الكيبورد بعد التحويل: لو البرنامج لسه ما غيّرهاش مش هنعرف الحرف ده هيطلع إيه
            var watch = Stopwatch.StartNew();
            while (layout != _expectedLayout && watch.Elapsed < Patience)
            {
                Thread.Sleep(1);
                layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(_focus, out _));
            }
            bool changed = layout == _expectedLayout;
            _expectedLayout = IntPtr.Zero;
            if (!changed) return null;
        }
        if (LayoutConverter.LanguageOf(layout) == null) return null;

        _keyState[Native.VK_SHIFT] = Native.IsDown(Native.VK_SHIFT) ? (byte)0x80 : (byte)0;
        _keyState[Native.VK_CAPITAL] = Native.CapsLockOn ? (byte)1 : (byte)0;
        _chars.Clear();
        // flags = 4: ما يغيّرش حالة الـ dead keys بتاعة المستخدم
        int n = Native.ToUnicodeEx(key.vkCode, key.scanCode, _keyState, _chars, _chars.Capacity, 4, layout);
        if (n <= 0 || n > _chars.Length) return null;
        var text = _chars.ToString(0, n);
        return text.All(c => c >= 32 && c != 127 && !char.IsSurrogate(c)) ? text : null;
    }

    /// <summary>مع أول حرف: نسأل عن الخانة في الخلفية، ومش بنبعت حاجة للقاموس غير لما نتأكد إنها مش باسورد.</summary>
    private void CheckField()
    {
        if (_probe == null)
        {
            _probe = FieldProbe.Start(_process, Native.WindowFieldKind(_focus), _tracker.NeedsFieldText,
                                      done => Post(() => { if (done == _probe) FieldKnown(); }));
            if (_probe == null) return; // السؤال اللي قبله لسه ما خلصش: هنجرب مع الحرف الجاي
        }
        switch (_probe.Kind)
        {
            case FieldKind.Text:
                Speller.Shared.Prefetch(MixedFix.Lookups(_tracker.Word, _converter!, Native.CapsLockOn));
                break;
            case FieldKind.Password:
                FieldKnown();
                break;
        }
    }

    /// <summary>الرد عن الخانة وصل</summary>
    private void FieldKnown()
    {
        if (_probe!.Kind == FieldKind.Text) { CheckField(); return; }
        Reset(keepContext: false);
        _blocked = true;
    }

    // ---- التحويل ----

    /// <summary>بيحوّل الكلمة الحالية (ومعاها اللي قبلها لو لازم)، وبيبعت الزرار اللي خلّصها بعدها.</summary>
    private bool FinishWord(in Native.KBDLLHOOKSTRUCT key, Stopwatch watch)
    {
        bool isSpace = key.vkCode == Native.VK_SPACE;
        var converter = _converter!;
        if (_blocked) { Reset(keepContext: false); return false; }

        bool capsLock = Native.CapsLockOn;
        bool switchKeyboard = _settings.SwitchKeyboard && converter.EnglishLayout != IntPtr.Zero && converter.ArabicLayout != IntPtr.Zero;
        string? textBefore = null;
        if (_tracker.Word.Length > 0)
        {
            var (kind, before) = _probe?.Result(Patience) ?? (FieldKind.Unknown, null);
            if (kind != FieldKind.Text) { Reset(keepContext: false); return false; }
            textBefore = before;
            var left = Patience - watch.Elapsed;
            if (left > TimeSpan.Zero) Speller.Shared.Wait(MixedFix.Lookups(_tracker.Word, converter, capsLock).ToList(), left);
        }
        _probe = null;

        var learned = _tracker.Ignored;
        var change = _tracker.Finish(isSpace, true, converter, capsLock, !switchKeyboard, textBefore);
        if (!ReferenceEquals(learned, _tracker.Ignored)) LearnedWords.Save(_tracker.Ignored);
        if (change == null) return false;

        uint sinceKey = unchecked((uint)Environment.TickCount - key.time);
        if (watch.ElapsedMilliseconds > TooLate || sinceKey is > TooLate and < 60_000) { Reset(); return false; }

        var old = string.Join(" ", change.From);
        bool sent = Native.ReplaceTyped(old.Length, string.Join(" ", change.To), (ushort)key.vkCode, (ushort)key.scanCode,
                                        (key.flags & Native.LLKHF_EXTENDED) != 0);
        if (!sent) { Reset(); return false; }

        if (switchKeyboard)
        {
            // الرسالة دي بتوصل للبرنامج قبل أي حرف المستخدم هيكتبه بعدها
            _expectedLayout = change.ToArabic ? converter.ArabicLayout : converter.EnglishLayout;
            Native.SwitchLayout(_expectedLayout, _focus);
        }
        _onConvert(change, _process);
        return true;
    }
}
