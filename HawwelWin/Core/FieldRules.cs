namespace Hawwel;

/// <summary>الخانة اللي عليها الكيبورد: ينفع نحوّل فيها وانت بتكتب؟</summary>
public enum FieldKind
{
    /// <summary>مش متأكدين (البرنامج ما ردّش أو مش بيقول): ما نلمسهاش، احتياطي لتكون باسورد</summary>
    Unknown,
    /// <summary>خانة كلام عادية</summary>
    Text,
    /// <summary>باسورد: ما نتابعش اللي بيتكتب فيها خالص</summary>
    Password,
}

/// <summary>
/// التحويل التلقائي بيشتغل فين وما بيشتغلش فين (من غير أي استدعاء لويندوز، علشان نقدر نختبره).
/// القاعدة: لازم نتأكد إنها خانة كلام عادية. أي شك = ما نحوّلش.
/// </summary>
public static class FieldRules
{
    /// <summary>
    /// الترمينال ومحررات الكود (الكلام فيها أوامر وأسماء متغيرات)، والأجهزة البعيدة والـ virtual machines
    /// (الكيبورد بتاعها مش بتاعنا)، وبرامج الباسوردات.
    /// </summary>
    private static readonly HashSet<string> ExcludedApps = new(StringComparer.OrdinalIgnoreCase)
    {
        // ترمينال
        "cmd", "powershell", "powershell_ise", "pwsh", "WindowsTerminal", "WindowsTerminalPreview", "conhost", "OpenConsole", "wt",
        "wsl", "bash", "mintty", "ConEmu", "ConEmu64", "Cmder", "alacritty", "wezterm-gui", "Hyper", "Tabby", "kitty", "warp",
        "ghostty", "putty", "kitty_portable", "MobaXterm", "Termius", "SecureCRT", "Xshell",
        // كود
        "Code", "Code - Insiders", "VSCodium", "Cursor", "Windsurf", "devenv", "Zed", "sublime_text", "notepad++", "atom",
        "idea64", "pycharm64", "webstorm64", "phpstorm64", "rider64", "clion64", "goland64", "rubymine64", "datagrip64", "rustrover64",
        "dataspell64", "fleet", "studio64", "eclipse", "netbeans64", "gvim", "vim", "nvim", "nvim-qt", "neovide", "emacs", "Ssms",
        "azuredatastudio", "Unity", "UnrealEditor", "arduino", "Arduino IDE", "matlab", "rstudio", "spyder", "qtcreator",
        // أجهزة بعيدة وvirtual machines
        "mstsc", "msrdc", "vmconnect", "vmware", "vmplayer", "VirtualBoxVM", "TeamViewer", "AnyDesk", "parsecd", "rustdesk", "vncviewer",
        // باسوردات وشاشات الأمان
        "KeePass", "KeePassXC", "1Password", "Bitwarden", "Dashlane", "NordPass", "Proton Pass", "ProtonPass", "LastPass",
        "CredentialUIBroker", "LogonUI", "consent",
    };

    public static bool IsExcluded(string? process) => process == null || ExcludedApps.Contains(process);

    /// <summary>متصفحات وبرامج مبنية على متصفح (WhatsApp، Teams، Slack…)</summary>
    private static bool IsBrowserFramework(string framework) => framework is "Chrome" or "Gecko" or "WebView" or "InternetExplorer";

    /// <summary>
    /// controlType: نوع العنصر زي ما UI Automation بيسمّيه ("Edit"، "Document"…).
    /// hasText: العنصر بيقول الكلام اللي جوّاه (TextPattern).
    /// </summary>
    public static FieldKind Classify(bool isPassword, string controlType, string framework, bool hasText, string? process)
    {
        if (isPassword) return FieldKind.Password;
        return controlType switch
        {
            "Edit" => FieldKind.Text,
            // في المتصفح، لو الرد "الصفحة كلها" يبقى المتصفح لسه ما جهّزش تفاصيلها، والخانة ممكن تكون باسورد
            "Document" => IsBrowserFramework(framework) ? FieldKind.Unknown : FieldKind.Text,
            // محررات الكلام في المواقع (contenteditable)، وخانات البحث اللي ليها قايمة اقتراحات
            "ComboBox" or "Group" or "Custom" or "Text" => hasText ? FieldKind.Text : FieldKind.Unknown,
            // خلية في Excel: أول حرف بيتكتب وهي لسه مش مفتوحة للكتابة
            "DataItem" => string.Equals(process, "EXCEL", StringComparison.OrdinalIgnoreCase) ? FieldKind.Text : FieldKind.Unknown,
            // زراير وقوايم وملفات: Backspace فيها بيعمل حاجة تانية خالص
            _ => FieldKind.Unknown,
        };
    }

    /// <summary>
    /// برامج فيها Ctrl+Shift+سهم بيحرّك رسمة أو يحدد خلايا لو المؤشر مش جوّه كلام: ما ينفعش نحدد فيها بالكيبورد.
    /// </summary>
    private static readonly string[] ArrowsMoveThings =
    {
        "Adobe", "Photoshop", "Illustrator", "InDesign", "AfterFX", "Premiere", "Animate", "EXCEL", "POWERPNT", "CorelDRW", "Figma",
        "acad", "blender", "Resolve",
    };

    /// <summary>البرنامج مش بيقول الكلام اللي جوّه الخانة: ينفع نحدد آخر كلمة بالزراير؟</summary>
    public static bool CanSelectWithKeys(string controlType, string? process)
    {
        if (process == null || ArrowsMoveThings.Any(p => process.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return false;
        return controlType is "" or "Edit" or "Document" or "ComboBox" or "Custom" or "Group" or "Text" or "Pane" or "Window";
    }

    /// <summary>خانات ويندوز القديمة (Edit / RichEdit) بتقول بنفسها هي باسورد ولا لأ، فمش محتاجين نستنى حد.</summary>
    public static FieldKind ClassifyWindow(string className, long style)
    {
        const long EsPassword = 0x20;
        // الأسماء دي بالظبط: أي خانة تانية ممكن تكون باسورد مرسوم بإيد البرنامج، فبنسأل UI Automation
        const string WinForms = "WindowsForms10.";
        if (className.StartsWith(WinForms, StringComparison.OrdinalIgnoreCase)) className = className[WinForms.Length..].Split('.')[0];
        bool edit = className.Equals("Edit", StringComparison.OrdinalIgnoreCase)
                    || className.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase);
        if (!edit) return FieldKind.Unknown;
        return (style & EsPassword) != 0 ? FieldKind.Password : FieldKind.Text;
    }
}
