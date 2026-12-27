using System.Text.Json;
using Hawwel;
using Hawwel.Tests;
using static Hawwel.Tests.T;

// اختبارات منطق "حوّل" على ويندوز. كل اختبار بيقول: المستخدم كتب إيه، والمفروض يظهر إيه.

string? Fix(string text, SpellCheck? spell = null, bool caps = false) => MixedFix.Fix(text, Converter, caps, spell)?.Text;

// ------------------------------------------------------------------
Section("1. قلب الكلام (الاختصار العادي)");

Equal("مرحبا", Converter.Convert("lvpfh"), "lvpfh → مرحبا");
Equal("hello", Converter.Convert("اثممخ"), "اثممخ → hello");
Equal("لا", Converter.Convert("b"), "زرار B بيكتب لا");
Equal("b", Converter.Convert("لا"), "لا لوحدها → b");
Equal("right", Converter.Convert("قهلاف"), "right مش ribt");
Equal("night", Converter.Convert("ىهلاف"), "night مش nibt");
Equal("about the right book", Converter.Convert(Wrong("about the right book")), "b و gh في نفس الجملة");
Equal("What", Converter.Convert("ًاشف"), "W كابيتال = تنوين");
Equal("Hello World", Converter.Convert(Wrong("Hello World")), "حروف كابيتال رايح جاي");
Equal("شكراً", Converter.Convert("a;vhW"), "تنوين");
Equal("hello", Converter.Convert("اثممخ\u200F"), "علامات الاتجاه المخفية بتتشال");
Equal("lvpfh", Converter.ToEnglish("ﻣﺮﺣﺒﺎ"), "أشكال الحروف المتشكّلة (After Effects)");
Equal("مرحبا", Converter.Convert("LVPFH", capsLock: true), "Caps Lock شغّال");
Equal("مرحبا", Converter.Convert("LVPFH"), "كله كابيتال وCaps Lock اتقفل");
Equal("a\n b", Converter.Convert("ش\n لا"), "المسافات والسطور زي ما هي");
True(LayoutConverter.IsToArabic("lvpfh ya"), "لاتيني ← عربي");
True(!LayoutConverter.IsToArabic("مرحبا a"), "عربي ← إنجليزي");

// ------------------------------------------------------------------
Section("2. تصليح الكلام المخلوط");

Equal("انا اسمي ashraf mohamed وشغال graphic designer", Fix("انا اسمي شساقشب ةخاشةثي وشغال لقشحاهؤ يثسهلىثق"), "المثال الأساسي");
Equal("هبعتلك file دلوقتي", Fix("هبعتلك بهمث دلوقتي"), "كلمة إنجليزي وسط عربي");
Equal("this is المشروع", Fix("this is hglav,u"), "كلمة عربي بعد إنجليزي");
Equal("please send the ملف", Fix("حمثشسث سثىي فاث lgt"), "الاتجاهين في نفس الجملة");
Equal("in the morning", Fix("هى فاث ةخقىهىل"), "كله غلط");
Equal("البيت.", Fix("hgfdj."), "النقطة في الآخر نقطة مش ز");
foreach (var fine in new[]
{
    "انا رايح الشغل بكرة ان شاء الله", "please send me the final version today", "ابعتلي الـ file على الـ email",
    "https://example.com/a?b=c", "me@example.com", "في 2026 عندنا 3 مشاريع", "my iPhone and GitHub", "CEO و HR", "", "   ", "123", "😀 👍",
})
    Equal(null, Fix(fine), $"صح وما يتغيّرش: \"{fine}\"");

// ------------------------------------------------------------------
Section("3. التحويل وانت بتكتب");

string Typed(string keys) => new Field().Type(keys).Text;

Equal("مرحبا ", Typed("lvpfh "), "عربي بالكيبورد الإنجليزي");
Equal("hello ", Typed("اثممخ "), "إنجليزي بالكيبورد العربي");
Equal("hello\n", Typed("اثممخ\n"), "بيتحوّل مع Enter كمان");
Equal("in the ", Typed("هى فاث "), "الكلمة التانية وضّحت إن الأولى غلط");
Equal("right now ", Typed(Wrong("right now") + " "), "right وانت بتكتب");
foreach (var sentence in new[]
{
    "hello my friend how are you today ", "انا رايح الشغل دلوقتي وهكلمك بعدين ", "ابعتلي الملف على email بتاعي ",
    "the meeting is at 5 in Cairo ", "id is in the tag ", "هي في البيت عن قريب ",
})
{
    var f = new Field().Type(sentence);
    Equal(sentence, f.Text, "صح وما يتغيّرش وانت بتكتب");
}
{
    // كل الكلمات الشائعة: الصح ما يتلمسش أبداً، والغلط يتصلّح في الغالب الأعم (من غير أي قاموس)
    using var reader = new StreamReader(typeof(Field).Assembly.GetManifestResourceStream("Hawwel.Assets.words-ar.txt")!);
    using var readerEn = new StreamReader(typeof(Field).Assembly.GetManifestResourceStream("Hawwel.Assets.words-en.txt")!);
    foreach (var (name, words) in new[] { ("العربي", Letters.Words(reader.ReadToEnd())), ("الإنجليزي", Letters.Words(readerEn.ReadToEnd())) })
    {
        True(words.Length > 1000, $"قايمة {name} اتحمّلت");
        var touched = words.Where(w => new Field().Type(w + " ").Text != w + " ").ToList();
        Equal("", string.Join(' ', touched), $"كل كلمات {name} الشائعة بتفضل زي ما هي");
        double ok = words.Count(w => new Field().Type(Wrong(w) + " ").Text == w + " ") / (double)words.Length;
        True(ok > 0.97, $"{name}: اتصلّح {ok:P1} من الكلمات الغلط (المفروض أكتر من 97%)");
    }
}

// ------------------------------------------------------------------
Section("4. Backspace والتعديل");

Equal("مرحب", Typed("lvpfh ⌫⌫"), "Backspace بيمسح عادي وما بيرجّعش التحويل");
Equal("مرحبا ", Typed("lvpfh ⌫ "), "مسح المسافة وكتبها تاني: الكلمة بتفضل زي ما هي");
Equal("مرحبتين ", Typed("lvpfh ⌫⌫تين "), "كمّل على كلمة اتحوّلت");
{
    var f = new Field().Type("lvpfh ⌫⌫⌫⌫⌫⌫lvpfh ");
    Equal("lvpfh ", f.Text, "مسحها وكتبها تاني زي ما كانت: قاصدها");
    True(f.Tracker.Ignored.Contains("lvpfh"), "واتعلّمها");
    Equal("lvpfh lvpfh ", f.Type("lvpfh ").Text, "ومش هتتحوّل تاني");
}
Equal("hello ", Typed("اثمممم⌫⌫خ "), "مسح وصلّح في نص الكلمة الغلط");
Equal("book ", Typed("لاخ⌫خخن "), "مسح جوّه كلمة فيها لا (زرار B = حرفين)");
{
    // المؤشر اتنقل بالأسهم لنص كلام موجود: الكلمة ممكن تكون ناقصة
    Equal("some lvpfh ", new Field("some ").Type("←lvpfh ").Text.Replace("مرحبا", "lvpfh"), "بعد مسافة");
    var part = new Field("abc") { Readable = true }.Type("←lvpfh ");
    Equal("abclvpfh ", part.Text, "آخر جزء من كلمة موجودة: ما يتلمسش");
    var blind = new Field("abc") { Readable = false }.Type("←lvpfh ");
    Equal("abclvpfh ", blind.Text, "ولو البرنامج مش بيقول اللي مكتوب: برضه ما يتلمسش");
    var click = new Field { Readable = false }.Type("🖱lvpfh ");
    Equal("مرحبا ", click.Text, "ضغطة ماوس في خانة جديدة: بيتحوّل عادي");
}
{
    // كتابة عشوائية فيها مسح كتير وتنقّل: عمرنا ما نمسح حاجة غير اللي المستخدم كاتبه بالظبط
    var random = new Random(7);
    var words = new[] { "lvpfh", "اثممخ", "hello", "مرحبا", "hgfdj", "فاث", "هى", "لاخخن", "a;vhW", "قهلاف", "book", "كتاب", ";dt", "،", "123" };
    int changes = 0;
    string? wrong = null;
    for (int round = 0; round < 3000 && wrong == null; round++)
    {
        var f = new Field { Readable = random.Next(2) == 0, KeyboardStays = random.Next(3) == 0 };
        for (int i = 0; i < 12 && f.WrongDelete == null; i++)
        {
            f.Type(words[random.Next(words.Length)]);
            if (random.Next(3) == 0) f.Type(string.Concat(Enumerable.Repeat("⌫", random.Next(1, 7))));
            if (random.Next(12) == 0) f.Type("←");
            f.Type(random.Next(10) == 0 ? "\n" : " ");
            if (random.Next(4) == 0) f.Type(string.Concat(Enumerable.Repeat("⌫", random.Next(1, 5))));
        }
        wrong = f.WrongDelete;
        changes += f.Changes.Count;
    }
    Equal(null, wrong, "الكلام اللي بيتمسح هو نفسه اللي على الشاشة، في 3000 جلسة كتابة عشوائية");
    True(changes > 3000, $"(الاختبار فعلاً فيه تحويلات: {changes})");
}

// ------------------------------------------------------------------
Section("5. التراجع والتعلّم");
{
    var f = new Field().Type("lvpfh ").PressShortcut();
    Equal("lvpfh ", f.Text, "الاختصار بعد التحويل على طول بيرجّع الكلمة");
    True(f.Tracker.Ignored.Contains("lvpfh"), "واتعلّم ما يحوّلهاش");
    Equal("lvpfh lvpfh ", f.Type("lvpfh ").Text, "ومش هتتحوّل تاني");
    Equal("lvpfh ", new Field("", f.Tracker.Ignored).Type("lvpfh ").Text, "ولا بعد ما البرنامج يتقفل ويتفتح");

    var late = new Field().Type("lvpfh ");
    late.Now += TimeSpan.FromSeconds(40);
    late.PressShortcut();
    True(!late.Tracker.Ignored.Contains("lvpfh"), "بعد نص دقيقة: ده تحويل عادي مش تراجع");

    var other = new Field().Type("lvpfh ");
    True(!other.Tracker.ManualFlip("كلام تاني"), "قلب كلام تاني ما بيعلّمش حاجة");

    var many = new TypingTracker(Enumerable.Range(0, 900).Select(i => "w" + i));
    Equal(500, many.Ignored.Count, "القايمة آخرها 500 كلمة");
    Equal("w899", many.Ignored[^1], "والأحدث هو اللي بيفضل");
}

// ------------------------------------------------------------------
Section("6. القاموس");
{
    var spell = Dictionary("farm", "leg", "zebra");
    Equal("farm ", new Field { Spell = spell }.Type("farm ").Text, "farm صح في القاموس: ما تتحوّلش لـ بشقة");
    Equal("leg ", new Field { Spell = spell }.Type("leg ").Text, "leg مش مثل");
    Equal("zebra ", new Field { Spell = spell }.Type(Converter.ToArabic("zebra") + " ").Text, "كلمة مش في القايمة بس في القاموس");
    var asked = MixedFix.Lookups("lvpfh", Converter, false).ToList();
    True(asked.Contains(("lvpfh", Lang.En)) && asked.Contains(("مرحبا", Lang.Ar)), "بنسأل القاموس عن القراءتين");
    var all = MixedFix.LookupsForText("hello مرحبا\nاثممخ", Converter, false).ToHashSet();
    True(all.Contains(("hello", Lang.En)) && all.Contains(("مرحبا", Lang.Ar)), "وعن كل كلمات النص");
}

// ------------------------------------------------------------------
Section("7. آخر كلمة قبل المؤشر");

Equal(5, LastWord.WordLength("hello world"), "آخر كلمة");
Equal(6, LastWord.WordLength("hello world "), "ومعاها المسافة اللي بعدها");
Equal(4, LastWord.WordLength("انا ;dt "), "الرموز جزء من الكلمة (;dt = كيف)");
Equal(4, LastWord.WordLength("so ًاشف"), "التشكيل في أول الكلمة");
Equal(0, LastWord.WordLength("hello\n"), "أول سطر جديد: مفيش كلمة");
Equal(0, LastWord.WordLength(""), "خانة فاضية");
Equal(0, LastWord.WordLength("   "), "مسافات بس");
Equal(3, LastWord.WordLength("\uFFFCabc"), "صورة قبل الكلمة");
Equal(11, LastWord.LineLength("first\nhello world"), "السطر لحد المؤشر");
Equal(11, LastWord.LineLength("first\r\nhello world"), "سطور ويندوز \\r\\n");
Equal(0, LastWord.LineLength("first\n   "), "سطر فاضي");
{
    // التحديد بالكيبورد (برامج مش بتقول اللي مكتوب فيها): Ctrl+Shift+← ممكن ياخد أكتر أو أقل من الكلمة
    Equal(("", "lvpfh"), LastWord.Split("lvpfh"), "كلمة واحدة");
    Equal(("some ", "lvpfh"), LastWord.Split("some lvpfh"), "أكتر من كلمة: الأولى ترجع زي ما هي");
    Equal(("some ", "lvpfh "), LastWord.Split("some lvpfh "), "والمسافة في الآخر");
    Equal(("a\n", ""), LastWord.Split("a\n"), "سطر جديد: مفيش كلمة");
}

// ------------------------------------------------------------------
Section("8. تحديد آخر كلمة بالكيبورد");
{
    foreach (bool rtl in new[] { false, true })
    {
        string side = rtl ? "سطر عربي" : "سطر إنجليزي";
        var box = new KeyBox("انا عايز ;dt", rtl);
        Equal(("", ";dt", rtl), box.Find(), $"{side}: الرمز جزء من الكلمة");
        Equal(";dt", box.Selected, $"{side}: الكلمة بس هي اللي متحددة");
        box = new KeyBox("some lvpfh ", rtl);
        Equal("lvpfh ", box.Find()?.Word, $"{side}: ومعاها المسافة اللي بعدها");
        box = new KeyBox("one two three", rtl, caret: 7);
        Equal("two", box.Find()?.Word, $"{side}: المؤشر في نص الكلام");
        box = new KeyBox("lvpfh", rtl);
        Equal("lvpfh", box.Find()?.Word, $"{side}: كلمة واحدة في الخانة");
        box = new KeyBox("", rtl);
        Equal(null, box.Find()?.Word, $"{side}: خانة فاضية");
    }

    // أي نص وأي مكان للمؤشر: يا إما الكلمة الصح بالظبط، يا إما ولا حاجة
    var random = new Random(7);
    var bits = new[] { "hello", "lvpfh", ";dt", "انا", "كلام", "l[jl]", "a", " ", " ", " ", "  ", "\n", "it's", "(ok)" };
    int wrong = 0, missedAtEnd = 0, all = 0;
    for (int i = 0; i < 20000; i++)
    {
        var text = string.Concat(Enumerable.Range(0, random.Next(2, 9)).Select(_ => bits[random.Next(bits.Length)]));
        var box = new KeyBox(text, random.Next(2) == 0, random.Next(3) == 0 ? random.Next(1, text.Length + 1) : null);
        int caret = box.Caret;
        var expected = LastWord.Split(text[..caret]).Word;
        if (expected.Length == 0) continue;
        all++;
        var found = box.Find();
        if (found == null)
        {
            if (caret == text.Length && expected.Length < 10) missedAtEnd++; // كلمة مليانة رموز: بيسيبها
            if (box.Caret != caret || box.Selected != "") wrong++;
        }
        else if (found.Value.Word != expected || box.Selected != found.Value.Before + expected || !text[..caret].EndsWith(box.Selected))
        {
            wrong++;
            if (wrong < 6) Console.WriteLine($"  rtl={box.Rtl} «{text.Replace("\n", "⏎")}» caret={caret}: {found} بدل «{expected}»");
        }
    }
    Equal(0, wrong, $"{all} حالة عشوائية: عمره ما يحدد كلمة غلط");
    Equal(0, missedAtEnd, "ولو المؤشر في آخر الكلام بيلاقيها دايماً");
}

// ------------------------------------------------------------------
Section("9. فين نحوّل وانت بتكتب وفين لأ");
{
    Equal(FieldKind.Password, FieldRules.Classify(true, "Edit", "Chrome", true, "chrome"), "باسورد في متصفح");
    Equal(FieldKind.Password, FieldRules.Classify(true, "Document", "", true, "app"), "باسورد أياً كان نوع الخانة");
    Equal(FieldKind.Text, FieldRules.Classify(false, "Edit", "Chrome", true, "chrome"), "خانة كلام في متصفح");
    Equal(FieldKind.Text, FieldRules.Classify(false, "Document", "Win32", true, "WINWORD"), "Word");
    Equal(FieldKind.Unknown, FieldRules.Classify(false, "Document", "Chrome", true, "chrome"), "المتصفح رد بالصفحة كلها: مش متأكدين");
    Equal(FieldKind.Unknown, FieldRules.Classify(false, "Pane", "", false, "game"), "برنامج مش بيقول: مش متأكدين");
    Equal(FieldKind.Unknown, FieldRules.Classify(false, "ListItem", "", false, "explorer"), "ملف في Explorer");
    Equal(FieldKind.Password, FieldRules.ClassifyWindow("Edit", 0x50010020), "خانة ويندوز باسورد");
    Equal(FieldKind.Text, FieldRules.ClassifyWindow("RICHEDIT50W", 0x50010000), "خانة ويندوز عادية");
    Equal(FieldKind.Password, FieldRules.ClassifyWindow("WindowsForms10.EDIT.app.0.141b42a_r8_ad1", 0x50010020), "WinForms باسورد");
    Equal(FieldKind.Unknown, FieldRules.ClassifyWindow("MyPasswordEdit", 0x50010000), "خانة مرسومة بإيد البرنامج: نسأله الأول");
    True(new[] { "cmd", "WindowsTerminal", "Code", "devenv", "mstsc", "KeePass", null }.All(FieldRules.IsExcluded), "الترمينال ومحررات الكود والباسوردات");
    True(!FieldRules.IsExcluded("WhatsApp") && !FieldRules.IsExcluded("WINWORD"), "البرامج العادية شغّالة");
    True(!FieldRules.CanSelectWithKeys("", "Photoshop") && !FieldRules.CanSelectWithKeys("DataItem", "EXCEL"), "الأسهم بتحرّك الرسمة: ما نحددش بيها");
    True(FieldRules.CanSelectWithKeys("Pane", "Telegram"), "برنامج مش بيقول اللي مكتوب فيه: نحدد بالكيبورد");
}

// ------------------------------------------------------------------
Section("10. النصوص (Strings.json)");
{
    using var s = typeof(Field).Assembly.GetManifestResourceStream("Hawwel.Strings.json")!;
    using var json = JsonDocument.Parse(s);
    var broken = json.RootElement.EnumerateObject().Where(p =>
    {
        string en = p.Value.GetProperty("en").GetString() ?? "", ar = p.Value.GetProperty("ar").GetString() ?? "";
        return en.Length == 0 || ar.Length == 0 || en.Contains("{0}") != ar.Contains("{0}") || en.Contains("{1}") != ar.Contains("{1}");
    }).Select(p => p.Name).ToList();
    Equal("", string.Join(' ', broken), "كل نص موجود بالعربي والإنجليزي وبنفس الخانات");
    Equal("", string.Join(' ', json.RootElement.EnumerateObject().GroupBy(p => p.Name).Where(g => g.Count() > 1).Select(g => g.Key)), "مفيش نص متكرر");
}

Console.WriteLine($"\n{(Failed == 0 ? "✓" : "✗")} نجح {Passed}، وقع {Failed}");
return Failed == 0 ? 0 : 1;
