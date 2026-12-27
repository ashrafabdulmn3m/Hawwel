using System.Text;

namespace Hawwel;

/// <summary>
/// بيبني جدول تحويل بين كيبورد US وأي كيبورد عربي مثبّت من تخطيطات ويندوز نفسها
/// (نفس فكرة نسخة الماك اللي بتستخدم UCKeyTranslate). التحويل نفسه في Core/LayoutConverter.cs.
/// </summary>
public sealed partial class LayoutConverter
{
    private const string UsKlid = "00000409";
    private const string ArabicKlid = "00000401"; // Arabic (101): احتياطي لو مفيش كيبورد عربي مثبّت
    private const uint LangArabic = 0x01;         // اللغة الأساسية: عربي (مصر، السعودية، ...)

    private const uint LangEnglish = 0x09;

    /// <summary>الكيبوردين اللي اتبنى عليهم الجدول (علشان نغيّر لغة الكيبورد بعد التحويل)</summary>
    public IntPtr EnglishLayout { get; private set; }
    public IntPtr ArabicLayout { get; private set; }

    /// <summary>أول كيبورد مثبّت عند المستخدم للغة دي (عربي: 101 أو 102 أو غيره، ولأي دولة).</summary>
    private static IntPtr FindInstalled(uint primaryLang)
    {
        foreach (var h in Native.InstalledLayouts())
        {
            uint langId = (uint)((long)h & 0xFFFF);   // الـ LANGID في الجزء الواطي من الـ HKL
            if ((langId & 0x3FF) == primaryLang) return h;
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindInstalledArabic() => FindInstalled(LangArabic);

    /// <summary>المستخدم عنده كيبورد إنجليزي وكيبورد عربي متسطّبين؟ (كارت الكيبوردات في الرئيسية)</summary>
    public static bool BothInstalled() => FindInstalled(LangEnglish) != IntPtr.Zero && FindInstalledArabic() != IntPtr.Zero;

    /// <summary>بيرجع null لو الكيبوردين مش متاحين.</summary>
    public static LayoutConverter? TryCreate()
    {
        var en = Native.LoadKeyboardLayout(UsKlid, Native.KLF_NOACTIVATE);
        var ar = FindInstalledArabic();
        if (ar == IntPtr.Zero) ar = Native.LoadKeyboardLayout(ArabicKlid, Native.KLF_NOACTIVATE); // احتياطي
        if (en == IntPtr.Zero || ar == IntPtr.Zero) return null;

        var c = new LayoutConverter
        {
            // للتبديل بعد التحويل لازم يكون الكيبورد متسطّب عند المستخدم فعلاً
            EnglishLayout = FindInstalled(LangEnglish),
            ArabicLayout = FindInstalledArabic(),
            Spell = Speller.Shared.IsValid,
        };
        foreach (uint scan in ScanCodes())
        {
            foreach (bool shift in new[] { false, true })
            {
                var e = CharFor(scan, shift, en);
                var a = CharFor(scan, shift, ar);
                if (e == null || a == null) continue;
                c.Add(e, a);
            }
        }
        return c._enToAr.Count > 0 ? c : null;
    }

    /// <summary>الصف الرقمي + الصفوف التلاتة بتوع الحروف (من غير Enter/Tab/Space).</summary>
    private static IEnumerable<uint> ScanCodes()
    {
        for (uint s = 0x02; s <= 0x0D; s++) yield return s; // 1 ... = 
        for (uint s = 0x10; s <= 0x1B; s++) yield return s; // Q ... ]
        for (uint s = 0x1E; s <= 0x29; s++) yield return s; // A ... ` 
        for (uint s = 0x2B; s <= 0x35; s++) yield return s; // \ Z ... /
    }

    private static string? CharFor(uint scan, bool shift, IntPtr hkl)
    {
        uint vk = Native.VkFromScan(scan, hkl);
        if (vk == 0) return null;

        var state = new byte[256];
        if (shift) state[Native.VK_SHIFT] = 0x80;

        var sb = new StringBuilder(8);
        // flags = 4: ما يغيّرش حالة الـ dead keys (Windows 10 1607+)
        int n = Native.ToUnicodeEx(vk, scan, state, sb, sb.Capacity, 4, hkl);
        if (n <= 0) return null; // 0 = مفيش حرف، سالب = dead key
        var s = sb.ToString(0, Math.Min(n, sb.Length));
        return s.All(ch => ch >= 32) ? s : null;
    }

    /// <summary>الكيبورد ده إنجليزي ولا عربي؟ null لو لغة تانية.</summary>
    internal static Lang? LanguageOf(IntPtr layout) => ((uint)((long)layout & 0xFFFF) & 0x3FF) switch
    {
        LangArabic => Lang.Ar,
        LangEnglish => Lang.En,
        _ => null,
    };
}
