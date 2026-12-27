using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Hawwel;

/// <summary>
/// قاموس ويندوز (Windows Spell Checking API)، بس من غير ما يعطّل الكتابة.
///
/// بنسأله بدري (وانت لسه بتكتب الكلمة) على thread لوحده وبنحفظ الرد، ولما تخلّص الكلمة بنلاقي الرد جاهز.
/// ولو اتأخر، أو القاموس مش متسطّب أصلاً (ويندوز بينزّله مع اللغة: "Basic typing")، بنكمّل من غيره:
/// LanguageModel بيقدر يحكم لوحده.
///
/// كله على الجهاز: مفيش كلمة بتطلع على النت.
/// </summary>
public sealed class Speller
{
    public static Speller Shared { get; } = new();

    private const int MaxCached = 20_000;
    private static readonly string[] ArabicTags = { "ar-EG", "ar-SA", "ar" };
    private static readonly string[] EnglishTags = { "en-US", "en-GB", "en" };

    private readonly object _lock = new();
    /// <summary>null = سألنا ومفيش قاموس للغة دي</summary>
    private readonly Dictionary<(Lang, string), bool?> _cache = new();
    private readonly HashSet<(Lang, string)> _pending = new();
    // الأحدث الأول: كلمة لسه بتتكتب أهم من كلام قديم
    private readonly BlockingCollection<(Lang Lang, string Word)> _queue = new(new ConcurrentStack<(Lang, string)>());
    private Thread? _thread;

    // على الـ thread بتاع القاموس بس
    private ISpellChecker? _arabic, _english;

    private Speller() { }

    /// <summary>رأي القاموس لو معروف (null = لسه، أو مفيش قاموس). ما بيستناش.</summary>
    public bool? IsValid(string word, Lang lang)
    {
        lock (_lock) return _cache.GetValueOrDefault((lang, word));
    }

    /// <summary>بيسأل عن الكلمات دي في الخلفية</summary>
    public void Prefetch(IEnumerable<(string Word, Lang Lang)> words)
    {
        lock (_lock)
        {
            foreach (var (word, lang) in words)
            {
                var key = (lang, word);
                if (_cache.ContainsKey(key) || !_pending.Add(key)) continue;
                _queue.Add(key);
            }
            if (_thread != null || _pending.Count == 0) return;
            _thread = new Thread(Work) { IsBackground = true, Name = "Hawwel speller" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
    }

    /// <summary>بيسأل عن الكلمات دي وبيستنى الردود، بس لحد المهلة بالكتير</summary>
    public void Wait(IReadOnlyCollection<(string Word, Lang Lang)> words, TimeSpan patience)
    {
        Prefetch(words);
        long deadline = Environment.TickCount64 + (long)patience.TotalMilliseconds;
        lock (_lock)
        {
            while (words.Any(w => _pending.Contains((w.Lang, w.Word))))
            {
                long left = deadline - Environment.TickCount64;
                if (left <= 0 || !Monitor.Wait(_lock, (int)left)) return;
            }
        }
    }

    // ---- الـ thread بتاع القاموس ----

    private void Work()
    {
        try
        {
            var factory = (ISpellCheckerFactory)new SpellCheckerFactory();
            _arabic = Create(factory, ArabicTags);
            _english = Create(factory, EnglishTags);
        }
        catch { /* الخدمة مش موجودة على الجهاز: كل الردود هتبقى null */ }

        foreach (var key in _queue.GetConsumingEnumerable())
        {
            bool? valid = Check(key.Word, key.Lang);
            lock (_lock)
            {
                if (_cache.Count > MaxCached) _cache.Clear();
                _cache[key] = valid;
                _pending.Remove(key);
                Monitor.PulseAll(_lock);
            }
        }
    }

    private static ISpellChecker? Create(ISpellCheckerFactory factory, string[] preferred)
    {
        foreach (var tag in preferred)
            if (factory.IsSupported(tag) != 0) return factory.CreateSpellChecker(tag);

        // أي لهجة تانية متسطّبة: ar-AE، en-AU…
        var language = preferred[^1];
        var tags = factory.GetSupportedLanguages();
        var one = new string[1];
        while (tags.Next(1, one, IntPtr.Zero) == 0)
            if (one[0].StartsWith(language + "-", StringComparison.OrdinalIgnoreCase)) return factory.CreateSpellChecker(one[0]);
        return null;
    }

    private bool? Check(string word, Lang lang)
    {
        var checker = lang == Lang.Ar ? _arabic : _english;
        if (checker == null || word.Length == 0) return null;
        // كلمة إنجليزي من غير ولا حرف متحرك: القواميس بتفتكرها اختصار وتعدّيها
        if (lang == Lang.En && !word.Any(c => "aeiouyAEIOUY".Contains(c))) return false;
        try
        {
            var errors = checker.Check(word);
            // S_OK = فيه غلطة، S_FALSE = خلص ومفيش أغلاط
            int hr = errors.Next(out var error);
            if (error != null) Marshal.ReleaseComObject(error);
            Marshal.ReleaseComObject(errors);
            return hr < 0 ? null : hr != 0;
        }
        catch { return null; }
    }

    // ---- COM (spellcheck.h) — الترتيب مهم ----

    [ComImport, Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")]
    private class SpellCheckerFactory { }

    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        IEnumString GetSupportedLanguages();
        int IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetLanguageTag();
        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
        // باقي الدوال مش محتاجينها
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        [PreserveSig] int Next([MarshalAs(UnmanagedType.IUnknown)] out object? error);
    }
}
