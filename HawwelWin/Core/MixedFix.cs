using System.Text;

namespace Hawwel;

/// <summary>
/// بيعرف الكلمات اللي اتكتبت بالكيبورد الغلط ويحوّلها، ويسيب الباقي زي ما هو.
/// "انا اسمي شساقشب ةخاشةثي وشغال لقشحاهؤ يثسهلىثق" ← "انا اسمي ashraf mohamed وشغال graphic designer"
///
/// نفس MixedFix.swift بالظبط (لو غيّرت حاجة هنا غيّرها هناك):
/// 1. كل كلمة ليها قراءتين: زي ما هي مكتوبة، أو بعد التحويل. LanguageModel بيدّي كل قراءة درجة.
/// 2. الحكم على الجملة كلها مرة واحدة (Viterbi): بندوّر على أحسن تفسير للكلام كله، مع تكلفة لـ:
///    - إن الكلمة اتكتبت بالكيبورد الغلط (Onset). لو اللي قبلها غلط برضه، التانية ببلاش تقريباً:
///      اللي نسي يغيّر الكيبورد بيكمّل بيه كذا كلمة.
///    - إن الكلام اتنقل من لغة للغة (LanguageSwitch).
///    فالكلمة اللي تنفع في اللغتين ("هس" = is) بتتحكم من اللي حواليها من الناحيتين.
/// </summary>
public static class MixedFix
{
    /// <summary>
    /// تكاليف القرار. التحويل وانت بتكتب محتاج تأكيد أكتر من الاختصار اللي انت دايس عليه بنفسك.
    /// Margin: فرق الثقة اللي لازم يكون بين التحويل وعدمه.
    /// </summary>
    public sealed record Costs(double Onset, double Margin, double Stay = 0.2, double LanguageSwitch = 1.8)
    {
        public static readonly Costs Shortcut = new(Onset: 3, Margin: 0);
        public static readonly Costs Typing = new(Onset: 3.5, Margin: 1.5);
    }

    // ---- النص كله (اختصار تصليح الكلام المخلوط) ----

    /// <summary>بيصلّح النص كله. بيرجّع null لو مفيش ولا كلمة محتاجة تتحوّل.</summary>
    public static (string Text, bool ToArabic)? Fix(string text, LayoutConverter converter, bool capsLock,
                                                    SpellCheck? spell = null, LanguageModel? model = null)
    {
        var pieces = new List<(string Text, bool IsWord)>();
        foreach (var (piece, isWord) in SplitWords(LayoutConverter.Normalize(text)))
        {
            if (!isWord) { pieces.Add((piece, false)); continue; }
            // كلمة نصها عربي ونصها إنجليزي: لو كلها على بعض كلمة واحدة نسيبها كده، وإلا كل لغة لوحدها
            var whole = Analyze(piece, converter, capsLock, spell, model);
            if (whole.IsMixed && whole.Flip == null) pieces.AddRange(SplitScripts(piece).Select(p => (p, true)));
            else pieces.Add((piece, true));
        }

        var words = Enumerable.Range(0, pieces.Count).Where(i => pieces[i].IsWord).ToList();
        var tokens = words.Select(i => Analyze(pieces[i].Text, converter, capsLock, spell, model)).ToList();
        var path = Decide(tokens, null, Costs.Shortcut);

        bool? lastToArabic = null;
        for (int n = 0; n < words.Count; n++)
        {
            if (!path.Flipped[n] || tokens[n].Flip is not { } flip) continue;
            pieces[words[n]] = (flip.Text, true);
            lastToArabic = flip.Lang == Lang.Ar;
        }
        if (lastToArabic is not { } toArabic) return null;
        return (string.Concat(pieces.Select(p => p.Text)), toArabic);
    }

    /// <summary>كل الكلمات اللي محتاجين رأي القاموس فيها في النص ده</summary>
    public static IEnumerable<(string Word, Lang Lang)> LookupsForText(string text, LayoutConverter converter, bool capsLock)
    {
        foreach (var (piece, isWord) in SplitWords(LayoutConverter.Normalize(text)))
        {
            if (!isWord) continue;
            foreach (var w in Lookups(piece, converter, capsLock)) yield return w;
            var parts = SplitScripts(piece);
            if (parts.Count < 2) continue;
            foreach (var part in parts)
                foreach (var w in Lookups(part, converter, capsLock)) yield return w;
        }
    }

    /// <summary>الكلمات والمسافات بالترتيب (كل مسافة لوحدها)</summary>
    private static IEnumerable<(string Text, bool IsWord)> SplitWords(string text)
    {
        int start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !char.IsWhiteSpace(text[i])) continue;
            if (i > start) yield return (text[start..i], true);
            if (i < text.Length) yield return (text[i].ToString(), false);
            start = i + 1;
        }
    }

    // ---- الحكم على الجملة (Viterbi) ----

    /// <summary>Wrong: الكلمة مكتوبة بالكيبورد الغلط</summary>
    public readonly record struct State(Lang Lang, bool Wrong);

    /// <summary>
    /// Flipped: أنهي كلمات تتحوّل. Confidence: الفرق بين "آخر كلمة تتحوّل" و"ما تتحوّلش".
    /// </summary>
    public static (bool[] Flipped, double Confidence, State? Last) Decide(IReadOnlyList<Token> tokens, State? start, Costs costs)
    {
        if (tokens.Count == 0) return (Array.Empty<bool>(), 0, start);

        // درجة أحسن طريق لحد كل حالة. State فاضية = لسه مفيش كلام نحكم منه
        var scores = new List<(State? State, double Score)> { (start, 0) };
        var back = new List<List<(State? State, int From, bool Flipped)>>();

        foreach (var token in tokens)
        {
            var next = new List<(State? State, double Score, int From, bool Flipped)>();
            void Offer(State? state, double score, int from, bool flipped)
            {
                int i = next.FindIndex(x => x.State == state && x.Flipped == flipped);
                if (i < 0) next.Add((state, score, from, flipped));
                else if (score > next[i].Score) next[i] = (state, score, from, flipped);
            }
            for (int i = 0; i < scores.Count; i++)
            {
                var (prev, prevScore) = scores[i];
                if (token.Lang is { } lang)
                {
                    double cost = Step(prev, new State(lang, false), token.KeepScore, costs);
                    Offer(new State(lang, token.KeyboardStillWrong), prevScore + cost, i, false);
                }
                else
                {
                    // رقم أو رمز: مش بيقول حاجة عن اللغة، فبنكمّل بنفس الحالة
                    Offer(prev, prevScore + token.KeepScore, i, false);
                }
                if (token.Flip is { } flip)
                {
                    var state = new State(flip.Lang, true);
                    Offer(state, prevScore + Step(prev, state, flip.Score, costs), i, true);
                }
            }
            scores = next.Select(x => (x.State, x.Score)).ToList();
            back.Add(next.Select(x => (x.State, x.From, x.Flipped)).ToList());
        }

        var last = back[^1];
        int at = 0;
        double bestFlip = double.NegativeInfinity, bestKeep = double.NegativeInfinity;
        for (int i = 0; i < scores.Count; i++)
        {
            if (scores[i].Score > scores[at].Score) at = i;
            if (last[i].Flipped) bestFlip = Math.Max(bestFlip, scores[i].Score);
            else bestKeep = Math.Max(bestKeep, scores[i].Score);
        }
        double confidence = double.IsNegativeInfinity(bestFlip) ? -1000
            : bestFlip - (double.IsNegativeInfinity(bestKeep) ? -1000 : bestKeep);
        var end = last[at].State;
        var result = new bool[tokens.Count];
        for (int n = back.Count - 1; n >= 0; n--)
        {
            result[n] = back[n][at].Flipped;
            at = back[n][at].From;
        }
        return (result, confidence, end);
    }

    private static double Step(State? prev, State cur, double score, Costs costs)
    {
        double s = score;
        if (cur.Wrong) s -= prev == cur ? costs.Stay : costs.Onset;
        if (prev is { } p && p.Lang != cur.Lang)
        {
            // الكلمة الدخيلة وسط لغة تانية بتبقى اسم أو مصطلح، مش أداة زي to أو في:
            // فما بنديهاش ميزة إنها شائعة جداً في لغتها
            s = Math.Min(s, s - score - 6.5) - costs.LanguageSwitch;
        }
        return s;
    }

    // ---- كلمة واحدة ----

    /// <summary>الكلمة بعد التحويل، ودرجتها</summary>
    public sealed record FlipReading(string Text, Lang Lang, double Score);

    /// <summary>
    /// Lang: لغة الحروف المكتوبة (null: رقم أو رمز، أو نص عربي ونص إنجليزي). KeepScore: درجة الكلمة زي ما هي.
    /// KeyboardStillWrong: اتصلّحت خلاص، بس الكيبورد لسه على اللغة الغلط (فاللي بعدها غالباً غلط برضه).
    /// </summary>
    public sealed record Token(string Text, Lang? Lang, double KeepScore, FlipReading? Flip,
                               bool IsMixed = false, bool KeyboardStillWrong = false);

    private static readonly HashSet<string> ApostropheEndings = new(StringComparer.Ordinal)
        { "'s", "'t", "'ll", "'re", "'ve", "'d", "'m" };

    public static Token Analyze(string raw, LayoutConverter converter, bool capsLock,
                                SpellCheck? spell = null, LanguageModel? model = null)
    {
        spell ??= converter.Spell;
        model ??= LanguageModel.Shared;
        var (keep, flips, isMixed) = ReadingsOf(raw, converter, capsLock);

        double Score(Reading x)
        {
            double sum = 0;
            foreach (var part in x.Parts)
            {
                bool? valid = spell(Spelling(part, x.Lang), x.Lang);
                bool known = valid == true || model.IsListed(part, x.Lang);
                double s = model.Score(part, x.Lang, valid);
                if (x.IsOriginal)
                {
                    // صح بلغتها: محتاجين سبب أقوى علشان نغيّرها
                    if (known) s += 1.5;
                }
                else if (!known)
                {
                    // مش معروفة حتى بعد التحويل (اسم مثلاً): لازم الفرق يكون كبير
                    s -= x.MustBeKnown ? 30 : 2;
                }
                // "hg'd": الفاصلة العليا في الإنجليزي ليها أشكال محدودة ('s، 't، 'll…)
                int mark = x.Lang == Lang.En ? part.IndexOf('\'') : -1;
                if (mark >= 0 && !model.IsListed(part, Lang.En)
                    && (!ApostropheEndings.Contains(part[mark..].ToLowerInvariant())
                        || !(model.IsListed(part[..mark], Lang.En) || (mark > 3 && known)))) s -= 4;
                // HR, CEO, USA… اختصارات: كابيتال قصيرة ومش محتاجة تكون في القاموس
                if (x.IsOriginal && !capsLock && x.Lang == Lang.En && part.Length is >= 2 and <= 5 && part.All(char.IsUpper))
                    s = Math.Max(s, part.Length <= 3 ? -8 : -11);
                sum += s;
            }
            return x.Penalty + sum;
        }

        // "شكل" الكلمة بعد التحويل بييجي من أحسن قراءة
        FlipReading? flip = null;
        foreach (var r in flips)
        {
            double s = Score(r);
            if (flip == null || s > flip.Score) flip = new FlipReading(r.Text, r.Lang, s);
        }
        if (keep == null) return new Token(raw, null, 0, null);

        if (isMixed)
        {
            // مثلاً أول حرف نزل قبل ما الكيبورد يتغيّر: "اello". بتتحوّل بس لو كلها على بعض كلمة معروفة
            double split = keep.Sum(Score);
            return flip != null && flip.Score > split + 3 && flip.Score > -13
                ? new Token(raw, null, split, flip, IsMixed: true)
                : new Token(raw, null, 0, null, IsMixed: true);
        }
        if (keep.Count == 0)
        {
            // "," لوحدها ممكن تكون "و"، و"÷" ممكن تكون "I"
            return new Token(raw, null, flip == null ? 0 : (Letters.Count(raw) == 1 ? -8 : -13), flip);
        }
        return new Token(raw, keep[0].Lang, keep.Max(Score), flip);
    }

    /// <summary>كل الكلمات اللي محتاجين رأي القاموس فيها علشان نحكم على الكلمة دي</summary>
    public static IEnumerable<(string Word, Lang Lang)> Lookups(string raw, LayoutConverter converter, bool capsLock)
    {
        var (keep, flips, _) = ReadingsOf(raw, converter, capsLock);
        return (keep ?? new List<Reading>()).Concat(flips)
            .SelectMany(r => r.Parts.Select(part => (Spelling(part, r.Lang), r.Lang)));
    }

    /// <summary>
    /// القاموس بيعدّي أي حاجة كابيتال أو مخلوطة (بيفتكرها اختصار)، فبنسأله عن الحروف الصغيرة.
    /// إلا لو أول حرف بس كابيتال: Cairo صح وcairo غلط.
    /// </summary>
    private static string Spelling(string part, Lang lang)
    {
        if (lang != Lang.En) return part;
        return part.Length > 1 && char.IsUpper(part[0]) && !part.Skip(1).Any(char.IsUpper) ? part : part.ToLowerInvariant();
    }

    // ---- قراءات الكلمة ----

    /// <summary>
    /// Text: الكلمة كاملة بالعلامات. Parts: أجزاء الكلمة من غير علامات ("and/or" ← and، or).
    /// MustBeKnown: تتقبل بس لو كلمة معروفة.
    /// </summary>
    private sealed record Reading(string Text, Lang Lang, IReadOnlyList<string> Parts, double Penalty,
                                  bool IsOriginal = false, bool MustBeKnown = false)
    {
        public Reading(string text, Lang lang, string part, double penalty, bool isOriginal = false)
            : this(text, lang, new[] { part }, penalty, isOriginal) { }
    }

    private static readonly HashSet<string> EndMarks = new(Letters.Elements("?!\"():.,؟،؛;…«»"), StringComparer.Ordinal);
    private static readonly string[] ArticlePrefixes = { "وال", "بال", "ال", "لل" };

    /// <summary>
    /// Keep: قراءتها زي ما هي (null: رقم أو رابط، ما نلمسهاش. فاضية: رمز لوحده). Flips: طرق تحويلها.
    /// </summary>
    private static (List<Reading>? Keep, List<Reading> Flips, bool IsMixed) ReadingsOf(string raw, LayoutConverter converter, bool capsLock)
    {
        var none = new List<Reading>();
        var token = LayoutConverter.Normalize(raw);
        var chars = Letters.Elements(token);
        if (token.StartsWith('-') && chars.Length <= 3) return (null, none, false); // -T
        bool hasArabic = token.Any(Letters.IsArabicLetter);
        bool hasLatin = chars.Any(Letters.IsAsciiLetter);

        if (!hasArabic && !hasLatin)
        {
            // و (حرف العطف) على زرار الفاصلة، وI بـ Shift على الكيبورد العربي بتكتب ÷
            if (token == "," && converter.Convert("a,").EndsWith('و'))
                return (none, new() { new Reading("و", Lang.Ar, "و", 0) }, false);
            if (chars.Length == 1 && !token.All(char.IsAscii) && converter.ToEnglish(token) == "I")
                return (none, new() { new Reading("I", Lang.En, "i", 0) }, false);
            // كلمات حروفها كلها رموز على الكيبورد الإنجليزي: ",[,]" = وجود، "[]]" = جدد
            if (chars.Length >= 3 && token.All(c => "[];',./`".Contains(c)) && token.Any(c => "[];'`".Contains(c))
                && Read(converter.ToArabic(token), Lang.Ar) is { } r)
                return (none, new() { r with { MustBeKnown = true } }, false);
            return (null, none, false);
        }
        var lower = token.ToLowerInvariant();
        if (token.Any(char.IsNumber) || lower.Contains('@') || lower.Contains("://", StringComparison.Ordinal)
            || lower.StartsWith("www.", StringComparison.Ordinal) || token.StartsWith('#') || chars.Length > 40)
            return (null, none, false);

        var flips = new List<Reading>();
        if (hasArabic && hasLatin)
        {
            var kept = SplitScripts(token)
                .Select(part => Read(part, part.Any(Letters.IsArabicLetter) ? Lang.Ar : Lang.En, original: true))
                .OfType<Reading>().ToList();
            flips.AddRange(converter.EnglishOptions(token).Select(o => Read(o, Lang.En)).OfType<Reading>());
            if (Read(converter.ToArabic(token), Lang.Ar) is { } arabic) flips.Add(arabic);
            return (kept, flips, true);
        }

        var source = hasArabic ? Lang.Ar : Lang.En;
        var target = source.Other();
        if (chars.Length == 1)
        {
            // حرف لوحده: بس a وI و"لا" (زرار B) ليهم معنى
            var c = target == Lang.Ar ? converter.Convert(token, capsLock) : converter.ToEnglish(token).ToLowerInvariant();
            bool ok = target == Lang.Ar ? c is "و" or "لا" : c is "a" or "i";
            if (ok) flips.Add(new Reading(c == "i" ? "I" : c, target, c, 0));
            return (new() { new Reading(token, source, token, 0, isOriginal: true) }, flips, false);
        }

        var keep = Read(token, source, original: true) ?? new Reading(token, source, token, -20);
        // كلها كابيتال ومن غير Caps Lock: غالباً اختصار (ID) مش كلمة عربي،
        var letters = chars.Where(Letters.IsLetter).ToArray();
        // أو كابيتال في النص (iOS، eGov): كتابة مقصودة
        bool deliberateCaps = source == Lang.En && !capsLock && letters.Length >= 2 && letters.Skip(1).Any(Letters.IsUpper);

        void Add(Reading? r, double extra = 0)
        {
            if (r == null || r.Text == token || flips.Any(f => f.Text == r.Text)) return;
            // "قط" ← r': حرف واحد وعلامة مش كلمة (إلا a وI)
            var joined = string.Concat(r.Parts);
            if (Letters.Count(joined) <= 1 && joined is not ("a" or "A" or "i" or "I")) return;
            flips.Add(r with { Penalty = r.Penalty - extra - (deliberateCaps ? 3 : 0), IsOriginal = false });
        }
        List<Reading> ConvertAll(string s, bool caps)
        {
            var options = target == Lang.Ar ? new List<string> { converter.Convert(s, caps) } : converter.EnglishOptions(s);
            // "لا" = b في العادي، وgh لو طلّعت كلمة معروفة (right)
            return options.Select((option, i) => Read(option, target) is { } r ? r with { Penalty = r.Penalty - (i == 0 ? 0 : 1.5) } : null)
                .OfType<Reading>().ToList();
        }

        // 1. الكلمة كلها زي الزراير اللي اتداست: "lvpfh" ← مرحبا، "اثممخو" ← hello,
        foreach (var r in ConvertAll(token, capsLock)) Add(r);

        // 2. العلامة اللي في الآخر علامة فعلاً (مش حرف في الكيبورد التاني): "hgfdj." ← البيت.
        int from = 0, to = chars.Length;
        string trail = "", lead = "";
        while (to > 0 && EndMarks.Contains(chars[to - 1]))
        {
            trail = chars[--to] + trail;
            if (to == 0) break;
            foreach (var r in ConvertAll(string.Concat(chars[..to]), capsLock))
            {
                // ";" حرف الكاف على الكيبورد العربي، ونادراً ما بتيجي كعلامة في الآخر
                Add(new Reading(r.Text + MapMarks(trail, target), target, r.Parts, r.Penalty - 1.5 * Letters.Count(trail)),
                    extra: trail.Contains(';') ? 5 : 1);
            }
        }
        while (from < to && chars[from] is "\"" or "(" or "«") lead += chars[from++];
        if (lead.Length > 0 && from < to && ConvertAll(string.Concat(chars[from..to]), capsLock).FirstOrDefault() is { } inner)
        {
            Add(new Reading(MapMarks(lead, target) + inner.Text + MapMarks(trail, target), target, inner.Parts,
                            inner.Penalty - 1.5 * (Letters.Count(lead) + Letters.Count(trail))));
        }

        // 3. Caps Lock كان شغّال: "LVPFH"
        if (target == Lang.Ar && letters.Length >= 2 && letters.All(Letters.IsUpper))
            foreach (var r in ConvertAll(token.ToLowerInvariant(), false)) Add(r);

        // 4. "الفهمث" = ال + file: كتب ال وبعدين كلمة إنجليزي من غير ما يغيّر الكيبورد
        if (target == Lang.En)
        {
            foreach (var prefix in ArticlePrefixes)
            {
                if (chars.Length < prefix.Length + 3 || string.Concat(chars[..prefix.Length]) != prefix) continue;
                foreach (var r in ConvertAll(string.Concat(chars[prefix.Length..]), capsLock))
                    Add(new Reading(prefix + r.Text, Lang.En, r.Parts, r.Penalty - 5, MustBeKnown: true));
                break;
            }
        }
        return (new() { keep }, flips, false);
    }

    /// <summary>بيقسم الكلمة لعلامات وكلام باللغة دي. null لو فيها حروف من اللغة التانية.</summary>
    private static Reading? Read(string text, Lang lang, bool original = false)
    {
        var chars = Letters.Elements(text);
        double penalty = 0;
        int start = 0, end = chars.Length;
        while (start < end && !IsLetter(chars[start], lang))
        {
            // علامة في أول الكلمة: القوس وعلامة التنصيص عاديين، والباقي نادر
            penalty -= "\"'(«-“‘*_[<$".Contains(chars[start], StringComparison.Ordinal) ? 1.5 : 7;
            start++;
        }
        while (end > start && !IsLetter(chars[end - 1], lang))
        {
            var l = chars[--end];
            penalty -= ".,!?:;،؟؛…\")'»”’-*_".Contains(l, StringComparison.Ordinal) ? 1.2
                     : "]>}".Contains(l, StringComparison.Ordinal) ? 2.5 : 5;
        }
        if (start == end) return null;
        var core = chars[start..end];

        // e.g.، p.m.، U.S.
        if (lang == Lang.En && core.Length >= 3 && core.Length % 2 == 1
            && Enumerable.Range(0, core.Length).All(i => i % 2 == 0 ? IsLetter(core[i], Lang.En) : core[i] == "."))
            return new Reading(text, lang, string.Concat(core.Where(c => c != ".")), penalty, original);

        var parts = new List<string>();
        var part = new StringBuilder();
        for (int i = 0; i < core.Length; i++)
        {
            var c = core[i];
            if (IsLetter(c, lang) || (lang == Lang.En && c is "'" or "’"))
            {
                // حرف كبير في نص الكلمة: iPhone وGitHub عاديين بس نادرين
                if (lang == Lang.En && i > 0 && Letters.IsUpper(c) && Letters.IsLower(core[i - 1])) penalty -= 1;
                part.Append(c == "’" ? "'" : c);
            }
            else if (Letters.IsLetter(c)) return null; // حرف من لغة تانية
            else
            {
                // رمز في النص: "and/or" و"google.com" عاديين، لكن ";[]" في نص كلمة إنجليزي يبقى كيبورد غلط
                penalty -= "-/_.&+".Contains(c, StringComparison.Ordinal) ? 2.5 : 8;
                if (part.Length > 0) parts.Add(part.ToString());
                part.Clear();
            }
        }
        if (part.Length > 0) parts.Add(part.ToString());
        return parts.Count == 0 ? null : new Reading(text, lang, parts, penalty, original);
    }

    // ---- Helpers ----

    private static bool IsLetter(string element, Lang lang) =>
        lang == Lang.Ar ? element.All(Letters.IsArabicLetter) : Letters.IsAsciiLetter(element);

    /// <summary>"مرحباhello" ← ["مرحبا", "hello"]: كل لغة لوحدها</summary>
    private static List<string> SplitScripts(string token)
    {
        var parts = new List<string>();
        var current = "";
        Lang? currentLang = null;
        foreach (var ch in Letters.Elements(token))
        {
            Lang? lang = IsLetter(ch, Lang.Ar) ? Lang.Ar : IsLetter(ch, Lang.En) ? Lang.En : null;
            if (lang != null && currentLang != null && lang != currentLang && current.Length > 0)
            {
                parts.Add(current);
                current = "";
            }
            currentLang = lang ?? currentLang;
            current += ch;
        }
        if (current.Length > 0) parts.Add(current);
        return parts;
    }

    /// <summary>علامات الترقيم حسب اللغة اللي رايحين لها: ? ↔ ؟ ، , ↔ ،</summary>
    private static string MapMarks(string s, Lang to) => string.Concat(s.Select(c => to == Lang.Ar
        ? c switch { '?' => '؟', ',' => '،', ';' => '؛', _ => c }
        : c switch { '؟' => '?', '،' => ',', '؛' => ';', _ => c }));
}
