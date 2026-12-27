namespace Hawwel.Tests;

/// <summary>أدوات الاختبارات: عدّ النجاح والفشل، كيبورد عربي (101)، وشاشة وهمية بنكتب عليها.</summary>
internal static class T
{
    public static int Passed { get; private set; }
    public static int Failed { get; private set; }

    public static void Section(string name) => Console.WriteLine($"\n{name}");

    public static void Equal<TValue>(TValue expected, TValue actual, string what)
    {
        if (EqualityComparer<TValue>.Default.Equals(expected, actual)) { Passed++; return; }
        Failed++;
        Console.WriteLine($"  ✗ {what}\n      المفروض: {expected}\n      اللي حصل: {actual}");
    }

    public static void True(bool ok, string what) => Equal(true, ok, what);

    // ---- الكيبورد: US وArabic (101) زي ما هم في ويندوز ----

    private static IEnumerable<(string En, string Ar)> Arabic101()
    {
        const string plainEn = "`1234567890-=qwertyuiop[]asdfghjkl;'\\zxcvnm,./";
        const string plainAr = "ذ1234567890-=ضصثقفغعهخحجدشسيبلاتنمكط\\ئءؤرىةوزظ";
        const string shiftEn = "~!@#$%^&*()_+QWERYUIOP{}ASDFHJKL:\"|ZXCVNM<>?";
        const string shiftAr = "\u0651!@#$%^&*)(_+\u064E\u064B\u064F\u064C" + "إ‘÷×؛<>" + "\u0650\u064D" + "][أـ،/:\"|~" + "\u0652" + "}{آ’,.؟";
        for (int i = 0; i < plainEn.Length; i++) yield return (plainEn[i].ToString(), plainAr[i].ToString());
        yield return ("b", "لا");
        for (int i = 0; i < shiftEn.Length; i++) yield return (shiftEn[i].ToString(), shiftAr[i].ToString());
        yield return ("T", "لإ");
        yield return ("G", "لأ");
        yield return ("B", "لآ");
    }

    public static readonly LayoutConverter Converter = new(Arabic101());

    /// <summary>اللي بيظهر لو كتبت الكلام ده وناسي تغيّر الكيبورد (أو العكس)</summary>
    public static string Wrong(string text) => string.Join(' ', text.Split(' ')
        .Select(w => LayoutConverter.IsToArabic(w) ? Converter.ToArabic(w) : Converter.ToEnglish(w)));

    /// <summary>قاموس صغير بديل لقاموس ويندوز (اللي مش موجود على كل الأجهزة)</summary>
    public static SpellCheck Dictionary(params string[] words)
    {
        var set = new HashSet<string>(words, StringComparer.Ordinal);
        return (w, _) => set.Contains(w);
    }
}

/// <summary>
/// خانة كتابة وهمية: بتكتب فيها زي المستخدم، وبتنفّذ التحويل بنفس الطريقة بتاعة الكيبورد الحقيقي
/// (Backspace لكل حرف وبعدين الكلام الجديد)، علشان نتأكد إن عمرنا ما بنمسح حرف مش بتاعنا.
/// </summary>
internal sealed class Field
{
    public string Text = "";
    public readonly TypingTracker Tracker;
    public readonly List<AutoPlanner.Change> Changes = new();
    public DateTime Now = new(2026, 1, 1);
    public bool KeyboardStays;
    /// <summary>البرنامج بيقول لنا اللي قبل المؤشر (UI Automation)؟</summary>
    public bool Readable = true;
    public SpellCheck? Spell;
    /// <summary>كلام اتمسح غلط (المفروض تفضل فاضية دايماً)</summary>
    public string? WrongDelete;

    public Field(string text = "", IEnumerable<string>? ignored = null)
    {
        Text = text;
        Tracker = new TypingTracker(ignored, () => Now);
    }

    /// <summary>بيكتب زرار زرار. "⌫" = مسح، "←" = سهم، "🖱" = ضغطة ماوس، "\n" = Enter</summary>
    public Field Type(string keys)
    {
        foreach (var key in keys.EnumerateRunes().Select(r => r.ToString()))
            switch (key)
            {
                case "⌫":
                    Tracker.Backspace();
                    if (Text.Length > 0) Text = Text[..^1];
                    break;
                case "←": Tracker.Reset(); break;
                case "🖱": Tracker.Reset(keepContext: false, inText: false); break;
                case " " or "\n": End(key); break;
                default:
                    Tracker.Type(key);
                    Text += key;
                    break;
            }
        return this;
    }

    private void End(string key)
    {
        var before = Text.EndsWith(Tracker.Word, StringComparison.Ordinal) ? Text[..^Tracker.Word.Length] : Text;
        var change = Tracker.Finish(key == " ", true, T.Converter, false, KeyboardStays, Readable ? before : null, Spell);
        if (change != null)
        {
            Changes.Add(change);
            var old = string.Join(' ', change.From);
            if (!Text.EndsWith(old, StringComparison.Ordinal)) WrongDelete = $"\"{Text}\" ← \"{old}\"";
            Text = Text[..^old.Length] + string.Join(' ', change.To);
        }
        Text += key;
    }

    /// <summary>الاختصار العادي على طول بعد التحويل: بيقلب آخر كلمة ويبلّغ المتابعة</summary>
    public Field PressShortcut()
    {
        int n = LastWord.WordLength(Text);
        var word = Text[^n..];
        var flipped = T.Converter.Convert(word);
        Text = Text[..^n] + flipped;
        Tracker.Reset();
        Tracker.ManualFlip(flipped);
        return this;
    }
}

/// <summary>خانة كلام بتفهم الأسهم وبس، زي Edit بتاع ويندوز: Ctrl+Shift+سهم بيقف عند الرموز، وفي السطر العربي الشمال = لقدّام.</summary>
internal sealed class KeyBox
{
    private readonly string _text;
    private int _anchor;
    public bool Rtl { get; }
    public int Caret { get; private set; }

    public KeyBox(string text, bool rtl, int? caret = null)
    {
        _text = text;
        Rtl = rtl;
        Caret = _anchor = caret ?? text.Length;
    }

    public string Selected => _text[Math.Min(_anchor, Caret)..Math.Max(_anchor, Caret)];

    public (string Before, string Word, bool CollapseLeft)? Find() => LastWord.FindWordWithKeys(
        left => { Caret = left == Rtl ? Next(Caret) : Previous(Caret); return Task.FromResult(Selected.Length == 0 ? null : Selected); },
        left =>
        {
            if (_anchor != Caret) Caret = left == Rtl ? Math.Max(_anchor, Caret) : Math.Min(_anchor, Caret);
            _anchor = Caret;
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();

    private static int Kind(char c) => char.IsWhiteSpace(c) ? 0 : char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark ? 1 : 2;

    private int Previous(int i)
    {
        while (i > 0 && Kind(_text[i - 1]) == 0) i--;
        if (i == 0) return 0;
        for (int kind = Kind(_text[i - 1]); i > 0 && Kind(_text[i - 1]) == kind; i--) { }
        return i;
    }

    private int Next(int i)
    {
        if (i < _text.Length)
            for (int kind = Kind(_text[i]); kind != 0 && i < _text.Length && Kind(_text[i]) == kind; i++) { }
        while (i < _text.Length && Kind(_text[i]) == 0) i++;
        return i;
    }
}
