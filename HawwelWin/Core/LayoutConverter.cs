using System.Text;

namespace Hawwel;

/// <summary>
/// بيحوّل النص بين الكيبورد الإنجليزي والعربي بجدول زراير. الملف ده من غير أي حاجة خاصة بويندوز علشان
/// نقدر نختبره؛ بناء الجدول من كيبوردات المستخدم في LayoutConverter.cs اللي برّه الفولدر ده.
/// </summary>
public sealed partial class LayoutConverter
{
    private const string LamAlef = "لا";

    private readonly Dictionary<string, string> _enToAr = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _arToEn = new(StringComparer.Ordinal);

    /// <summary>قاموس الجهاز، علشان نختار بين ribt و right. من غيره بنعتمد على LanguageModel لوحده.</summary>
    public SpellCheck Spell { get; set; } = (_, _) => null;

    private LayoutConverter() { }

    /// <summary>keys: كل زرار بيكتب إيه على الكيبورد الإنجليزي وإيه على العربي.</summary>
    public LayoutConverter(IEnumerable<(string En, string Ar)> keys)
    {
        foreach (var (en, ar) in keys) Add(en, ar);
    }

    private void Add(string en, string ar)
    {
        _enToAr[en] = ar;
        _arToEn[ar] = en;
    }

    /// <summary>
    /// يحوّل النص تلقائياً حسب الاتجاه.
    /// capsLock: حالة Caps Lock وقت التحويل، علشان الحروف الكبيرة بسببه ما تتحوّلش كأنها Shift.
    /// </summary>
    public string Convert(string text, bool capsLock = false)
    {
        text = Normalize(text);
        if (IsToArabic(text)) return Map(FixCapsLock(text, capsLock), _enToAr);
        return MapWords(text, BestEnglish);
    }

    /// <summary>
    /// زرار B بيكتب "لا"، وكمان G وبعده H بيكتبوا "لا": فـ "قهلاف" ممكن تكون ribt أو right.
    /// بنرجّع كل الاحتمالات (لحد 3 مرات في الكلمة).
    /// </summary>
    public List<string> EnglishOptions(string word)
    {
        word = Normalize(word);
        var pieces = word.Split(LamAlef);
        if (!_arToEn.TryGetValue(LamAlef, out var b) || b != "b" || pieces.Length < 2 || pieces.Length > 4)
            return new List<string> { Map(word, _arToEn) };

        var options = new List<string> { Map(pieces[0], _arToEn) };
        foreach (var piece in pieces.Skip(1))
        {
            var rest = Map(piece, _arToEn);
            options = options.SelectMany(o => new[] { o + "b" + rest, o + "gh" + rest }).ToList();
        }
        return options;
    }

    private string BestEnglish(string word)
    {
        var options = EnglishOptions(word);
        string best = options[0];
        if (options.Count == 1) return best;
        double bestScore = double.NegativeInfinity;
        foreach (var option in options)
        {
            var core = TrimPunctuation(option);
            double score = LanguageModel.Shared.Score(core, Lang.En, Spell(core.ToLowerInvariant(), Lang.En));
            if (score > bestScore) (best, bestScore) = (option, score);
        }
        return best;
    }

    private static string TrimPunctuation(string s)
    {
        int start = 0, end = s.Length;
        while (start < end && char.IsPunctuation(s[start])) start++;
        while (end > start && char.IsPunctuation(s[end - 1])) end--;
        return s[start..end];
    }

    /// <summary>بيطبّق التحويل على كل كلمة لوحدها والمسافات زي ما هي.</summary>
    private static string MapWords(string text, Func<string, string> convert)
    {
        var sb = new StringBuilder(text.Length);
        int start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !char.IsWhiteSpace(text[i])) continue;
            if (i > start) sb.Append(convert(text[start..i]));
            if (i < text.Length) sb.Append(text[i]);
            start = i + 1;
        }
        return sb.ToString();
    }

    /// <summary>تحويل في اتجاه محدد: الحروف اللي بلغة تانية بتفضل زي ما هي ("اello" ← "hello")</summary>
    public string ToEnglish(string text) => Map(Normalize(text), _arToEn);
    public string ToArabic(string text) => Map(Normalize(text), _enToAr);

    /// <summary>
    /// بعض البرامج (زي After Effects) بتنسخ العربي بأشكال الحروف المتشكّلة (Presentation Forms: ﻣ ﺮ ﺣ ﺒ ﺎ ﻻ)
    /// بدل الحروف العادية (م ر ح ب ا لا)، ومعاها علامات اتجاه مخفية. بنرجّعها للحروف العادية الأول.
    /// </summary>
    public static string Normalize(string text)
    {
        if (!text.Any(c => IsBidiMark(c) || IsPresentationForm(c))) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var element in Letters.Elements(text))
        {
            if (element.All(IsBidiMark)) continue;
            sb.Append(element.Any(IsPresentationForm) ? element.Normalize(NormalizationForm.FormKC) : element); // ﻣ → م، ﻻ → لا
        }
        return sb.ToString();
    }

    /// <summary>علامات الاتجاه المخفية (LRM/RLM/LRE…/LRI…) ملهاش لازمة في التحويل</summary>
    private static bool IsBidiMark(char c) =>
        c is >= '\u200E' and <= '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    private static bool IsPresentationForm(char c) => c is >= '\uFB50' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF';

    /// <summary>النص هيتحوّل لعربي؟ (لو أغلب حروفه لاتيني)</summary>
    public static bool IsToArabic(string text)
    {
        text = Normalize(text);
        int latin = text.Count(char.IsAsciiLetter);
        int arabic = text.Count(ch => ch >= 0x0600 && ch <= 0x06FF);
        return latin > arabic;
    }

    /// <summary>
    /// لو Caps Lock شغّال: كل حرف لاتيني ظاهر بعكس الـ Shift الحقيقي، فنقلب حالته.
    /// لو مقفول لكن كل الحروف كبيرة (والمستخدم قفله بعد الكتابة): نصغّرها.
    /// </summary>
    private static string FixCapsLock(string text, bool capsLock)
    {
        if (capsLock) return TransformAscii(text, swap: true);
        int upper = text.Count(char.IsAsciiLetterUpper), lower = text.Count(char.IsAsciiLetterLower);
        return upper >= 2 && lower == 0 ? TransformAscii(text, swap: false) : text;
    }

    // swap = true: يقلب حالة الحروف اللاتينية، swap = false: يصغّر الكبيرة بس
    private static string TransformAscii(string text, bool swap) => string.Create(text.Length, (text, swap), (span, s) =>
    {
        for (int i = 0; i < span.Length; i++)
        {
            char c = s.text[i];
            span[i] = char.IsAsciiLetterUpper(c) ? (char)(c + 32)
                    : s.swap && char.IsAsciiLetterLower(c) ? (char)(c - 32) : c;
        }
    });

    private static string Map(string text, Dictionary<string, string> table)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            // نجرب حرفين الأول (علشان "لا")
            if (i + 1 < text.Length && table.TryGetValue(text.Substring(i, 2), out var two))
            { sb.Append(two); i += 2; continue; }

            var one = text[i].ToString();
            sb.Append(table.TryGetValue(one, out var m) ? m : one);
            i++;
        }
        return sb.ToString();
    }
}
