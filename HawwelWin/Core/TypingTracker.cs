using State = Hawwel.MixedFix.State;
using Word = Hawwel.AutoPlanner.Word;

namespace Hawwel;

/// <summary>
/// بيتابع الكلام اللي بيتكتب (الكلمة الحالية، واللي قبلها، والمسح والتعديل) ويقرر إمتى نحوّل.
/// من غير أي كيبورد أو شاشة، علشان نقدر نختبره. نفس TypingTracker.swift.
///
/// علشان ما يضايقش وانت بتعدّل:
///   - Backspace بيمسح عادي (ما بيرجّعش التحويل). للتراجع: الاختصار العادي على طول، وحوّل بيتعلّم الكلمة.
///   - لو مسحت كلمة اتحوّلت وكتبتها تاني زي ما كانت، يبقى قاصدها: مش هتتحوّل تاني.
///   - لو المؤشر اتنقل (أسهم، ماوس، اختصار)، ما بنحوّلش غير لما نتأكد إن الكلمة كاملة مش جزء من كلمة.
/// </summary>
public sealed class TypingTracker
{
    private const int MaxIgnored = 500;

    /// <summary>الكلمة اللي بتتكتب دلوقتي (زي ما ظهرت على الشاشة)</summary>
    public string Word { get; private set; } = "";

    /// <summary>الكلمات اللي قبلها على طول (بين كل واحدة والتانية مسافة واحدة، والمؤشر ما اتحرّكش)</summary>
    public IReadOnlyList<Word> History => _history;
    private List<Word> _history = new();

    /// <summary>لغة الكلام اللي بيتكتب في الخانة دي</summary>
    public State? State { get; private set; }

    /// <summary>متأكدين إن الكلمة الحالية متابعينها من أولها (بدأت بعد مسافة/Enter إحنا شفناها)</summary>
    public bool Trusted { get; private set; }

    /// <summary>المؤشر اتنقل بالأسهم أو اختصار، يعني ممكن يكون في نص كلام (مش بالماوس في خانة جديدة)</summary>
    private bool _movedInText;

    /// <summary>الكلمة الحالية جاية من تحويل (المستخدم مسح المسافة بعدها): أصلها قبل التحويل</summary>
    private string? _wordOriginal;

    /// <summary>المستخدم مسح في كلمة حوّلناها: لو كتبها تاني زي ما كانت، يبقى قاصدها</summary>
    private string? _rejected;

    /// <summary>آخر تحويل: لو المستخدم قلبه بالاختصار في خلال نص دقيقة، نتعلّم ما نحوّلهوش تاني</summary>
    private (IReadOnlyList<string> From, DateTime At)? _recent;

    /// <summary>كلام المستخدم مش عايزه يتحوّل (الأقدم الأول)</summary>
    public IReadOnlyList<string> Ignored => _ignored;
    private List<string> _ignored;
    private HashSet<string> _ignoredSet;

    private readonly Func<DateTime> _now;

    public TypingTracker(IEnumerable<string>? ignored = null, Func<DateTime>? now = null)
    {
        _ignored = ignored?.TakeLast(MaxIgnored).ToList() ?? new();
        _ignoredSet = new(_ignored, StringComparer.Ordinal);
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>محتاجين نعرف اللي مكتوب قبل المؤشر علشان نحكم؟</summary>
    public bool NeedsFieldText => !Trusted || State == null;

    // ---- الأحداث ----

    /// <summary>
    /// المؤشر ممكن يكون اتنقل: نبدأ كلمة جديدة ومش متأكدين هي بتبدأ منين.
    /// keepContext: نفس الخانة (لغة الكلام بتفضل). inText: اتنقل بالأسهم/اختصار (مش ماوس أو برنامج تاني).
    /// </summary>
    public void Reset(bool keepContext = true, bool inText = true)
    {
        Word = "";
        _history = new();
        _wordOriginal = null;
        Trusted = false;
        _movedInText = inText;
        if (keepContext) return;
        State = null;
        _rejected = null;
    }

    public void Type(string text)
    {
        Word += text;
        // رابط أو كلام طويل من غير مسافات
        if (Word.Length > 40) Reset();
    }

    public void Backspace()
    {
        if (Word.Length == 0)
        {
            if (_history.Count > 0)
            {
                // مسح المسافة: رجعنا لآخر الكلمة اللي قبلها
                var previous = _history[^1];
                _history.RemoveAt(_history.Count - 1);
                Word = previous.Text;
                _wordOriginal = previous.Original;
                State = previous.Before;
            }
            else
            {
                Trusted = false; // رجعنا لكلام ما شفناهوش وهو بيتكتب
                _movedInText = true;
            }
            return;
        }
        // ويندوز بيمسح التشكيل لوحده ("اً" = مسحتين)، و"لا" بتاعة زرار B حرفين برضه
        Word = Word[..^1];
        if (_wordOriginal != null)
        {
            _rejected = _wordOriginal;
            _wordOriginal = null;
        }
    }

    /// <summary>
    /// الكلمة خلصت بمسافة أو Enter أو Tab. بيرجّع التبديل المطلوب (لو فيه).
    /// textBefore: اللي مكتوب في الخانة قبل ما الكلمة تبدأ (أو بعد أول كام حرف منها)، null لو مش معروف.
    /// </summary>
    public AutoPlanner.Change? Finish(bool isSpace, bool enabled, LayoutConverter converter, bool capsLock, bool keyboardStays,
                                      string? textBefore, SpellCheck? spell = null)
    {
        var done = new Word(Word, State, _wordOriginal);
        var change = enabled && Word.Length > 0 ? Decide(converter, capsLock, keyboardStays, textBefore, spell) : null;

        if (!isSpace || Word.Length == 0)
        {
            _history = new(); // سطر جديد أو مسافتين ورا بعض: مش هنرجع للي قبل كده
        }
        else if (change != null)
        {
            int again = Math.Min(_history.Count, change.From.Count - 1);
            _history.RemoveRange(_history.Count - again, again);
            for (int i = 0; i < change.From.Count; i++) _history.Add(new Word(change.To[i], done.Before, change.From[i]));
        }
        else if (Trusted) _history.Add(done);
        else _history = new();

        if (_history.Count > AutoPlanner.MaxHistory) _history.RemoveRange(0, _history.Count - AutoPlanner.MaxHistory);
        Word = "";
        _wordOriginal = null;
        Trusted = true; // الكلمة الجاية بتبدأ بعد الزرار ده على طول
        _movedInText = false;
        return change;
    }

    private AutoPlanner.Change? Decide(LayoutConverter converter, bool capsLock, bool keyboardStays, string? textBefore, SpellCheck? spell)
    {
        bool retyped = _rejected == Word;
        _rejected = null;
        if (_wordOriginal != null) return null; // إحنا اللي كاتبينها
        // مسح الكلمة اللي حوّلناها وكتبها تاني زي ما كانت: قاصدها، ومش هنحوّلها تاني
        if (retyped) { Learn(new[] { Word }); return null; }

        int space = -1; // آخر مسافة في اللي قبل المؤشر
        if (textBefore != null)
            for (space = textBefore.Length - 1; space >= 0 && !char.IsWhiteSpace(textBefore[space]); space--) { }

        if (!Trusted)
        {
            // المؤشر اتنقل: نتأكد إن الكلمة كاملة، مش آخر جزء من كلمة موجودة
            if (textBefore != null)
            {
                // ممكن أول كام حرف من الكلمة نفسها يكونوا وصلوا الخانة
                if (!Word.StartsWith(textBefore[(space + 1)..], StringComparison.Ordinal)) return null;
                Trusted = true;
            }
            else if (_movedInText) return null;
        }

        var start = State;
        if (start == null && textBefore != null && space >= 0 && AutoPlanner.LanguageOf(textBefore[..space]) is { } lang)
            start = new State(lang, false);

        var plan = AutoPlanner.Plan(Word, Trusted ? _history : Array.Empty<Word>(), start, converter, capsLock,
                                    _ignoredSet, keyboardStays, spell);
        State = plan.State;
        if (plan.Change != null) _recent = (plan.Change.From, _now());
        return plan.Change;
    }

    // ---- التعلّم ----

    /// <summary>
    /// المستخدم قلب الكلام بالاختصار: لو قلب حاجة إحنا لسه محوّلينها، يبقى مش عايزها تتحوّل.
    /// بيرجّع true لو اتعلّم حاجة.
    /// </summary>
    public bool ManualFlip(string result)
    {
        if (_recent is not { } r || _now() - r.At >= TimeSpan.FromSeconds(30)) return false;
        var undone = Letters.Words(result).Where(w => r.From.Contains(w)).ToArray();
        if (undone.Length == 0) return false;
        Learn(undone);
        _recent = null;
        State = null;
        return true;
    }

    private void Learn(IReadOnlyCollection<string> words)
    {
        _ignored = _ignored.Where(w => !words.Contains(w)).Concat(words).TakeLast(MaxIgnored).ToList();
        _ignoredSet = new(_ignored, StringComparer.Ordinal);
    }
}
