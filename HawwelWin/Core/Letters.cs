using System.Globalization;

namespace Hawwel;

/// <summary>لغة الكلام المقصودة</summary>
public enum Lang { Ar, En }

/// <summary>رأي القاموس في الكلمة: true صح، false غلط، null = مفيش قاموس أو لسه ما ردّش.</summary>
public delegate bool? SpellCheck(string word, Lang lang);

/// <summary>
/// أدوات صغيرة للنصوص. المقارنات كلها Ordinal: مقارنات C# الافتراضية بتتأثر بلغة الجهاز
/// وبتتجاهل التشكيل، وده بيبوّظ الحكم على الكلام العربي.
/// </summary>
internal static class Letters
{
    public static Lang Other(this Lang lang) => lang == Lang.Ar ? Lang.En : Lang.Ar;

    /// <summary>كود اللغة</summary>
    public static string Code(this Lang lang) => lang == Lang.Ar ? "ar" : "en";

    /// <summary>الحروف زي ما الإنسان بيشوفها: "جّ" حرف واحد (ج وعليها شدّة).</summary>
    public static string[] Elements(string s)
    {
        bool simple = true;
        foreach (char c in s)
            if (c >= 0x0300 && !(c >= 0x0621 && c <= 0x064A)) { simple = false; break; }
        if (simple)
        {
            var chars = new string[s.Length];
            for (int i = 0; i < chars.Length; i++) chars[i] = s[i].ToString();
            return chars;
        }
        var list = new List<string>(s.Length);
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext()) list.Add(e.GetTextElement());
        return list.ToArray();
    }

    public static int Count(string s) => Elements(s).Length;

    public static bool IsAsciiLetter(string element) => element.Length == 1 && char.IsAsciiLetter(element[0]);

    public static bool IsUpper(string element) => element.Length > 0 && char.IsUpper(element[0]);

    public static bool IsLower(string element) => element.Length > 0 && char.IsLower(element[0]);

    /// <summary>حرف في أي لغة (والتشكيل العربي لوحده بيتحسب حرف)</summary>
    public static bool IsLetter(string element) =>
        element.Length > 0 && (char.IsLetter(element, 0) || (element[0] >= 0x064B && element[0] <= 0x0657));

    /// <summary>الحروف والتشكيل (الفواصل العربي ، ؛ ؟ مش حروف)</summary>
    public static bool IsArabicLetter(char c) => (c >= 0x0621 && c <= 0x0652) || (c >= 0x066E && c <= 0x06D3);

    public static string[] Words(string s) =>
        s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
