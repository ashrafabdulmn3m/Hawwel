using State = Hawwel.MixedFix.State;

namespace Hawwel;

/// <summary>
/// قرار التحويل التلقائي: الكلمة اللي لسه مكتوبة تتحوّل ولا لأ (من غير أي كيبورد أو شاشة، علشان نقدر نختبره).
///
/// بنحكم على الكلمة ومعاها الكلمات اللي قبلها على طول. لو الكلمة دي وضّحت إن اللي قبلها كان غلط برضه
/// ("هى فاث" ← in the)، بيتصلّحوا مع بعض.
/// </summary>
public static class AutoPlanner
{
    /// <summary>
    /// كلمة خلصت ولسه المؤشر بعدها على طول. Before: حالة الكلام قبلها.
    /// Original: لو إحنا حوّلناها، كانت مكتوبة إزاي قبل التحويل.
    /// </summary>
    public sealed record Word(string Text, State? Before, string? Original);

    /// <summary>From: الكلام اللي على الشاشة (الكلمة الحالية واللي قبلها لو هتتصلّح معاها)</summary>
    public sealed record Change(IReadOnlyList<string> From, IReadOnlyList<string> To, bool ToArabic);

    /// <summary>أكتر عدد كلمات بنرجعله</summary>
    public const int MaxHistory = 6;

    /// <summary>
    /// Change: التبديل لو فيه. State: حالة الكلام بعد الكلمة دي.
    /// keyboardStays: الكيبورد مش هيتغيّر بعد التحويل، يعني الكلمة الجاية هتتكتب غلط برضه.
    /// </summary>
    public static (Change? Change, State? State) Plan(string word, IReadOnlyList<Word> history, State? state, LayoutConverter converter,
        bool capsLock, IReadOnlySet<string> ignored, bool keyboardStays = false, SpellCheck? spell = null, LanguageModel? model = null)
    {
        if (ignored.Contains(word)) return (null, state);
        var current = MixedFix.Analyze(word, converter, capsLock, spell, model);
        if (current.Flip is not { } flip)
            return (null, current.Lang is { } typed ? new State(typed, false) : state);

        var tokens = new List<MixedFix.Token>();
        foreach (var w in history)
        {
            var t = MixedFix.Analyze(w.Text, converter, capsLock, spell, model);
            tokens.Add(w.Original == null && !ignored.Contains(w.Text) ? t
                : new MixedFix.Token(t.Text, t.Lang, t.KeepScore, null, KeyboardStillWrong: w.Original != null && keyboardStays));
        }
        tokens.Add(current);

        var start = history.Count > 0 ? history[0].Before : state;
        var result = MixedFix.Decide(tokens, start, MixedFix.Costs.Typing);
        if (!result.Flipped[^1] || result.Confidence <= MixedFix.Costs.Typing.Margin)
        {
            // مش هتتحوّل. لو إحنا متأكدين إنها صح، هي اللي بتقول لغة الكلام
            bool sure = result.Confidence < -1.5;
            return (null, sure && current.Lang is { } lang ? new State(lang, false) : state);
        }

        // الكلمات اللي قبلها على طول واللي طلعت غلط برضه
        var from = new List<string> { word };
        var to = new List<string> { flip.Text };
        for (int i = history.Count - 1; i >= 0; i--)
        {
            if (!result.Flipped[i] || tokens[i].Flip is not { } f || f.Lang != flip.Lang) break;
            from.Insert(0, history[i].Text);
            to.Insert(0, f.Text);
        }
        return (new Change(from, to, flip.Lang == Lang.Ar), new State(flip.Lang, keyboardStays));
    }

    /// <summary>لغة آخر كام كلمة في الكلام (null: مش واضح)</summary>
    public static Lang? LanguageOf(string text)
    {
        var tail = text.Length > 60 ? text[^60..] : text;
        int arabic = tail.Count(c => c >= 0x0621 && c <= 0x064A);
        int latin = tail.Count(char.IsAsciiLetter);
        if (arabic + latin < 3) return null;
        if (arabic >= (arabic + latin) * 0.7) return Lang.Ar;
        if (latin >= (arabic + latin) * 0.7) return Lang.En;
        return null;
    }
}
