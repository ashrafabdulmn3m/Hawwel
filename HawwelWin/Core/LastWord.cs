namespace Hawwel;

/// <summary>
/// لو المستخدم داس الاختصار ومفيش كلام محدد: بنحسب آخر كلمة قبل المؤشر علشان تتحوّل.
///
/// الكلمة = كل الحروف اللي قبل المؤشر لحد أول مسافة (ومعاها المسافات اللي بعدها لو فيه).
/// مش بنعتمد على حدود الكلمة بتاعة ويندوز علشان الكلام المكتوب غلط فيه رموز
/// (مثلاً "كيف" بالكيبورد الإنجليزي = ";dt") وويندوز بيعتبر ";" فاصل بين كلمتين.
/// </summary>
public static partial class LastWord
{
    public enum Scope
    {
        /// <summary>آخر كلمة قبل المؤشر (قلب الكلام)</summary>
        Word,
        /// <summary>السطر لحد المؤشر (تصليح الكلام المخلوط: بيحوّل الكلمات الغلط بس، فآمن ناخد السطر كله)</summary>
        Line,
    }

    /// <summary>مكان صورة أو زرار جوّه الكلام (UI Automation بيحطّه بدلها)</summary>
    private const char EmbeddedObject = '\uFFFC';

    private static bool IsBreak(char c) => char.IsWhiteSpace(c) || c == EmbeddedObject;

    public static int LengthOf(Scope scope, string textBefore) =>
        scope == Scope.Word ? WordLength(textBefore) : LineLength(textBefore);

    /// <summary>
    /// طول آخر كلمة في الآخر، ومعاها المسافات اللي بعدها. لو قبل المؤشر سطر جديد على طول: مفيش كلمة.
    /// </summary>
    public static int WordLength(string text)
    {
        int i = text.Length;
        while (i > 0 && text[i - 1] is ' ' or '\t' or '\u00A0') i--;
        int end = i;
        while (i > 0 && !IsBreak(text[i - 1])) i--;
        return i < end ? text.Length - i : 0;
    }

    /// <summary>طول السطر من أوله لحد المؤشر، لو فيه كلام مش مسافات بس</summary>
    public static int LineLength(string text)
    {
        int i = text.Length;
        while (i > 0 && !(text[i - 1] is '\n' or '\r' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029' or EmbeddedObject)) i--;
        return text.AsSpan(i).IsWhiteSpace() ? 0 : text.Length - i;
    }

    /// <summary>
    /// الكلام اللي اتحدد بالكيبورد ممكن يبقى فيه أكتر من كلمة: Before يرجع زي ما هو، وWord هي اللي تتحوّل.
    /// </summary>
    public static (string Before, string Word) Split(string selected)
    {
        int n = WordLength(selected);
        return (selected[..^n], selected[^n..]);
    }

    // ---- التحديد بالكيبورد ----

    /// <summary>
    /// بيحدد آخر كلمة قبل المؤشر بـ Ctrl+Shift+سهم وبس (برامج مش بتقولنا اللي مكتوب فيها).
    /// ويندوز بيقف عند الرموز ("كيف" بالكيبورد الإنجليزي = ";dt" وويندوز بيعتبر ";" كلمة لوحدها)،
    /// فبنوسّع التحديد لحد ما نلاقي مسافة قبل الكلمة أو نوصل لأول الخانة.
    ///
    /// extend(left): بيوسّع التحديد كلمة ناحية الشمال أو اليمين، ويرجّع الكلام المحدد (null لو مفيش).
    /// collapse(left): سهم من غير Shift: بيشيل التحديد ويحط المؤشر على طرفه.
    /// Before: كلام اتحدد قبل الكلمة غصب عننا وهيرجع زي ما هو. CollapseLeft: السهم اللي بيرجّع المؤشر مكانه.
    /// </summary>
    public static async Task<(string Before, string Word, bool CollapseLeft)?> FindWordWithKeys(
        Func<bool, Task<string?>> extend, Func<bool, Task> collapse)
    {
        // في السطر العربي الشمال = لقدّام، فلو طلع إنه الاتجاه الغلط بنجرّب التاني
        foreach (bool left in new[] { true, false })
        {
            var text = await extend(left);
            if (text == null) continue;
            var smaller = text;
            bool wrongWay = false, sure = false, tooLong = false;
            int steps = 1;
            while (!(sure && Split(text).Before.Length > 0))
            {
                tooLong = steps > 10;
                if (tooLong) break;
                var longer = await extend(left);
                if (longer == null || longer.Length <= text.Length) break;
                // التحديد كبر من الآخر: ده الكلام اللي بعد المؤشر مش اللي قبله
                wrongWay = !longer.EndsWith(text, StringComparison.Ordinal);
                if (wrongWay) break;
                sure = sure || !longer.StartsWith(text, StringComparison.Ordinal);
                smaller = text;
                text = longer;
                steps++;
            }
            if (wrongWay || tooLong)
            {
                await collapse(!left);
                if (tooLong) return null;
                continue;
            }
            if (!sure)
            {
                // وصلنا لطرف الخانة من غير ما نعرف الاتجاه: ممكن يكون الكلام اللي بعد المؤشر في سطر عربي. لو فيه كلام على الناحية
                // التانية كمان مش هنعرف مين فيهم اللي قبل المؤشر، فما نلمسش حاجة
                await collapse(!left);
                if (await extend(!left) != null) { await collapse(left); return null; }
                for (int i = 0; i < steps; i++) if (await extend(left) == null) return null;
            }

            var (before, word) = Split(text);
            if (word.Length > 0 && before.Length > 0 && word == smaller)
            {
                // آخر خطوة كانت زيادة: نرجع فيها علشان ما نلمسش غير الكلمة
                if (await extend(!left) == word) return ("", word, !left);
                if (await extend(left) != text) word = "";
            }
            if (word.Length > 0) return (before, word, !left);
            await collapse(!left);
            return null;
        }
        return null;
    }
}
