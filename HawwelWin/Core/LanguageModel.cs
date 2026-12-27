using System.IO;
using System.Text;

namespace Hawwel;

/// <summary>
/// بيقيس الكلمة "طبيعية" قد إيه في لغة معيّنة: لوغاريتم احتمالها (رقم سالب، والأقرب للصفر أحسن).
///
/// بيجمع 4 مصادر وياخد أحسنهم (نفس LanguageModel.swift بالظبط):
/// 1. ترتيب الكلمات الشائعة (words-ar.txt / words-en.txt، من الأشيع للأقل): "في" أشيع بكتير من "هس"
/// 2. كلمة شائعة بزوايد عربي: "والمشروع" = و + ال + مشروع، "ملفاتها" = ملفات + ها
/// 3. قاموس ويندوز لو موجود: الكلمة صح إملائياً بس مش في القايمة
/// 4. تتابع الحروف (trigrams): "ashraf" مش في القاموس بس شكلها كلمة، و"شساقشب" لأ
///
/// كله في الذاكرة ومن غير أي حاجة بتستنى، فينفع يتنادى وانت بتكتب من أي thread.
/// </summary>
public sealed class LanguageModel
{
    private static readonly Lazy<LanguageModel> LazyShared = new(() => new LanguageModel(Load("words-ar"), Load("words-en")));
    public static LanguageModel Shared => LazyShared.Value;

    private static string Load(string name)
    {
        using var s = typeof(LanguageModel).Assembly.GetManifestResourceStream($"Hawwel.Assets.{name}.txt");
        if (s == null) return "";
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }

    private readonly Model _ar, _en;
    /// <summary>الكلمات اللي آخرها "ى" فعلاً (على، حتى). الباقي ("هى"، "فى") كتابة أقل من "هي" و"في"</summary>
    private readonly HashSet<string> _alefMaqsura;

    public LanguageModel(string arabic, string english)
    {
        var ar = Letters.Words(arabic);
        _alefMaqsura = new HashSet<string>(ar.Where(w => w[^1] == 'ى').Select(w => Normalize(w, Lang.Ar)), StringComparer.Ordinal);
        _ar = new Model(ar.Select(w => Normalize(w, Lang.Ar)), "ابتثجحخدذرزسشصضطظعغفقكلمنهويةىءؤئ",
            new[] { "ال", "و", "ب", "ل", "وال", "ه", "م" }, new[] { "ها", "هم", "ه", "ك", "ي", "ين", "ات", "نا" });
        _en = new Model(Letters.Words(english).Select(w => Normalize(w, Lang.En)), "abcdefghijklmnopqrstuvwxyz'",
            new[] { "re", "un" }, new[] { "s", "ed", "ing", "er", "ly", "ion", "'s" });
    }

    private Model For(Lang lang) => lang == Lang.Ar ? _ar : _en;

    /// <summary>valid: رأي القاموس في الكلمة (null = مفيش قاموس أو لسه ما ردّش، فبنكمّل من غيره)</summary>
    public double Score(string word, Lang lang, bool? valid)
    {
        var w = Normalize(word, lang);
        if (w.Length == 0) return -30;
        var model = For(lang);
        int count = w.Length;

        double chars = model.CharScore(w);
        double best = -5.5 + chars;
        if (lang == Lang.Ar) best -= MisplacedLetters(w) * 5;

        if (model.Words.TryGetValue(w, out var listed)) best = Math.Max(best, listed);
        if (Affixed(w, lang) is double affixed) best = Math.Max(best, affixed);
        if (valid == true && count > 1)
        {
            // القاموس بيقبل اختصارات وكلمات قصيرة ملهاش معنى كتير، فالقصير بناخده بحذر
            double shortWord = count == 2 ? 3.0 : count == 3 ? 1.5 : 0;
            best = Math.Max(best, Math.Max(-13.5, -8.5 + 0.3 * chars) - shortWord);
        }
        if (lang == Lang.Ar && word.Length > 0 && word[^1] == 'ى' && !_alefMaqsura.Contains(w)) best -= 1.5;
        return best;
    }

    public bool IsListed(string word, Lang lang) => For(lang).Words.ContainsKey(Normalize(word, lang));

    // ---- توحيد شكل الكلمة ----

    /// <summary>
    /// عربي: من غير تشكيل ولا تطويل، والألفات والهاء/التاء المربوطة في الآخر واحد (الناس بتكتبهم بالطريقتين).
    /// والحرف المتكرر للتطويل بيتقصّر: "هههههه" ← "هه"، "soooo" ← "soo"
    /// </summary>
    public static string Normalize(string word, Lang lang)
    {
        var sb = new StringBuilder(word.Length);
        foreach (char ch in lang == Lang.En ? word.ToLowerInvariant() : word)
        {
            char c = ch;
            if (lang == Lang.Ar)
            {
                if ((c >= 0x064B && c <= 0x0652) || c == 0x0640) continue;
                if (c is 'أ' or 'إ' or 'آ' or 'ٱ') c = 'ا';
            }
            else if (c == '’') c = '\'';
            if (sb.Length >= 2 && sb[^1] == c && sb[^2] == c) continue;
            sb.Append(c);
        }
        if (lang == Lang.Ar && sb.Length > 1)
        {
            if (sb[^1] == 'ة') sb[^1] = 'ه';
            if (sb[^1] == 'ى') sb[^1] = 'ي';
        }
        return sb.ToString();
    }

    /// <summary>ة و ى بييجوا في آخر الكلمة بس. في الكلام المكتوب بالكيبورد الغلط بييجوا في أي حتة (m و n)</summary>
    private static int MisplacedLetters(string w) => w.AsSpan(0, w.Length - 1).Count('ة') + w.AsSpan(0, w.Length - 1).Count('ى');

    // ---- الزوايد (و، ال، ب… / ها، هم، ين…) ----

    private static readonly string[] ArPrefixes = { "", "ال", "و", "ف", "ب", "ل", "ك", "وال", "بال", "فال", "كال", "لل", "ولل", "وب", "ول",
        "ه", "ح", "س", "م", "وم", "ي", "ت", "ن", "ا", "بي", "بت", "بن", "هي", "هت", "هن", "سي", "ست", "وي", "وت" };
    private static readonly string[] ArSuffixes = { "", "ه", "ها", "هم", "ك", "كم", "نا", "ي", "ني", "ين", "ون", "ات", "ان", "وا", "و", "ش",
        "ته", "تها", "تهم", "تك", "تي", "تنا", "يه", "هاش", "لك", "له", "لي", "لنا", "يها", "ا", "ت" };
    private static readonly string[] EnSuffixes = { "'s", "s", "es", "ed", "d", "ing", "er", "ers", "ly", "y", "ness", "able", "ment" };

    private double? Affixed(string w, Lang lang)
    {
        double? best = null;
        var words = For(lang).Words;
        void Consider(string stem, double cost)
        {
            if (!words.TryGetValue(stem, out var s)) return;
            // الأدوات الشائعة (في، من…) مش بتاخد زوايد زي الأسماء: ما نديهاش ميزة إنها شائعة
            best = Math.Max(best ?? -100, Math.Min(s, -7) - cost);
        }
        if (lang == Lang.En)
        {
            foreach (var suffix in EnSuffixes)
            {
                if (w.Length < suffix.Length + 3 || !w.EndsWith(suffix, StringComparison.Ordinal)) continue;
                var stem = w[..^suffix.Length];
                Consider(stem, 2.5);
                if (suffix != "s" && suffix != "'s") Consider(stem + "e", 3); // making ← make
            }
            return best;
        }
        foreach (var prefix in ArPrefixes)
        {
            if (!w.StartsWith(prefix, StringComparison.Ordinal)) continue;
            foreach (var suffix in ArSuffixes)
            {
                if (prefix.Length == 0 && suffix.Length == 0) continue;
                if (w.Length - prefix.Length - suffix.Length < 3 || !w.EndsWith(suffix, StringComparison.Ordinal)) continue;
                var stem = w[prefix.Length..^suffix.Length];
                Consider(stem, (prefix.Length == 0 ? 0 : 2) + (suffix.Length == 0 ? 0 : 2));
                // ملفاتها ← ملف + ات، شركتنا ← شركه
                if (suffix.Length > 0 && suffix[0] == 'ت') Consider(stem + "ه", 3);
            }
        }
        return best;
    }

    // ---- لغة واحدة ----

    private sealed class Model
    {
        /// <summary>لوغاريتم احتمال كل كلمة في القايمة (قانون زيف: الكلمة رقم r احتمالها حوالي 0.1/r)</summary>
        public readonly Dictionary<string, double> Words = new(StringComparer.Ordinal);
        private readonly Dictionary<char, int> _index = new();
        private readonly int _size;
        /// <summary>لوغاريتم احتمال كل حرف بعد الحرفين اللي قبله</summary>
        private readonly double[] _table;

        public Model(IEnumerable<string> list, string alphabet, string[] prefixes, string[] suffixes)
        {
            foreach (var w in list)
                if (!Words.ContainsKey(w)) Words[w] = Math.Log(0.11 / (Words.Count + 2.7));

            // 0 = أول/آخر الكلمة، 1 = أي حرف مش في الأبجدية
            foreach (char c in alphabet) _index.TryAdd(c, _index.Count + 2);
            int n = _size = _index.Count + 2;
            var c3 = new double[n * n * n];
            void Count(string w, double weight)
            {
                int a = 0, b = 0;
                for (int i = 0; i <= w.Length; i++)
                {
                    int c = i < w.Length ? _index.GetValueOrDefault(w[i], 1) : 0;
                    c3[(a * n + b) * n + c] += weight;
                    (a, b) = (b, c);
                }
            }
            foreach (var w in Words.Keys)
            {
                Count(w, 1);
                if (w.Length < 3) continue;
                foreach (var p in prefixes) Count(p + w, 0.15);
                foreach (var s in suffixes) Count(w + s, 0.15);
            }

            // احتمال كل حرف: من حرفين قبله، ولو قليل نرجع لحرف واحد، وبعدين لتكرار الحرف نفسه
            var c2 = new double[n * n];
            var c1 = new double[n];
            for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                    for (int c = 0; c < n; c++)
                    {
                        double v = c3[(a * n + b) * n + c];
                        c2[b * n + c] += v;
                        c1[c] += v;
                    }
            double total = c1.Sum();
            _table = new double[n * n * n];
            var p2 = new double[n];
            for (int b = 0; b < n; b++)
            {
                double bTotal = 0;
                for (int c = 0; c < n; c++) bTotal += c2[b * n + c];
                for (int c = 0; c < n; c++)
                {
                    double p1 = (c1[c] + 0.5) / (total + 0.5 * n);
                    p2[c] = (c2[b * n + c] + 4 * p1) / (bTotal + 4);
                }
                for (int a = 0; a < n; a++)
                {
                    int row = (a * n + b) * n;
                    double abTotal = 0;
                    for (int c = 0; c < n; c++) abTotal += c3[row + c];
                    for (int c = 0; c < n; c++) _table[row + c] = Math.Log((c3[row + c] + 3 * p2[c]) / (abTotal + 3));
                }
            }
        }

        public double CharScore(string w)
        {
            int a = 0, b = 0;
            double sum = 0;
            foreach (char ch in w)
            {
                int c = _index.GetValueOrDefault(ch, 1);
                sum += c == 1 ? -9 : _table[(a * _size + b) * _size + c];
                (a, b) = (b, c);
            }
            return sum + _table[(a * _size + b) * _size];
        }
    }
}
