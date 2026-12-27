using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Hawwel;

/// <summary>الإعدادات في %AppData%\Hawwel\settings.json (بديل UserDefaults/AppStorage).</summary>
public sealed class Settings
{
    // الافتراضي Ctrl+Alt+K (Ctrl+K لوحدها بتتعارض مع "إدراج رابط" في Word والمتصفحات)
    public uint HotkeyModifiers { get; set; } = Native.MOD_CONTROL | Native.MOD_ALT;
    public uint HotkeyVk { get; set; } = 0x4B; // K
    // تصليح الكلام المخلوط: Ctrl+Alt+Shift+K
    public uint FixHotkeyModifiers { get; set; } = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT;
    public uint FixHotkeyVk { get; set; } = 0x4B;
    public bool ShowTray { get; set; } = true;
    public bool HasLaunchedBefore { get; set; }
    public string Theme { get; set; } = "system";         // light | dark | system
    public string Language { get; set; } = "";            // ar | en (فاضي = أول مرة)
    public bool SidebarCollapsed { get; set; }
    public bool PlaySound { get; set; }                   // نغمة خفيفة عند التحويل
    public bool SwitchKeyboard { get; set; } = true;      // غيّر لغة الكيبورد بعد التحويل
    public bool ConvertLastWord { get; set; } = true;     // لو مفيش كلام محدد، حوّل آخر كلمة
    public bool FixMixed { get; set; } = true;            // بيتا: تصليح الكلام المخلوط بالاختصار
    public bool AutoConvert { get; set; }                 // بيتا: التحويل التلقائي وانت بتكتب
    public bool AutoCheckUpdates { get; set; } = true;    // الفحص الدوري من GitHub (ممكن المستخدم يقفله)
    public bool AutoInstallUpdates { get; set; }          // نزّل التحديث في الخلفية
    public DateTime? LastUpdateCheck { get; set; }
    public string LastNotifiedUpdate { get; set; } = "";  // علشان الإشعار ما يتكررش لنفس الإصدار

    /// <summary>"رجّع كل الإعدادات": كل اللي في البانل يرجع للافتراضي.
    /// التشغيل مع الجهاز ولغة الواجهة والإحصائيات بيفضلوا زي ما هم.</summary>
    public void ResetToDefaults()
    {
        var d = new Settings();
        HotkeyModifiers = d.HotkeyModifiers;
        HotkeyVk = d.HotkeyVk;
        FixHotkeyModifiers = d.FixHotkeyModifiers;
        FixHotkeyVk = d.FixHotkeyVk;
        ShowTray = d.ShowTray;
        Theme = d.Theme;
        SidebarCollapsed = d.SidebarCollapsed;
        PlaySound = d.PlaySound;
        SwitchKeyboard = d.SwitchKeyboard;
        ConvertLastWord = d.ConvertLastWord;
        FixMixed = d.FixMixed;
        AutoConvert = d.AutoConvert;
        AutoCheckUpdates = d.AutoCheckUpdates;
        AutoInstallUpdates = d.AutoInstallUpdates;
        Save();
    }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hawwel", "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch { /* ملف تالف: نرجع للافتراضي */ }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    // ---- التشغيل مع بداية ويندوز (بديل SMAppService) ----
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Hawwel";

    public static bool LaunchAtLogin
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(RunName) is string;
        }
    }

    public static void SetLaunchAtLogin(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(RunName, false);
    }
}
