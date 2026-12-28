#if STORE
using Windows.ApplicationModel;
#else
using Microsoft.Win32;
#endif

namespace Hawwel;

public enum LoginResult
{
    Ok,
    Failed,
    /// <summary>المستخدم (أو مدير الجهاز) قافله من ويندوز نفسه، والبرنامج مش مسموحله يفتحه تاني</summary>
    Blocked
}

/// <summary>التشغيل مع بداية ويندوز (بديل SMAppService)</summary>
public static class LoginItem
{
#if STORE
    // برامج الستور كتابتها في الـ registry معزولة عن ويندوز، فلازم StartupTask
    private const string TaskId = "HawwelStartup"; // نفس الاسم في Store/AppxManifest.xml

    /// <summary>ويندوز هو اللي فتحنا مع بداية الجهاز، فمنطلّعش النافذة. لو المستخدم فتحنا من قايمة Start لازم يشوفها.</summary>
    public static bool StartHidden
    {
        get
        {
            try { return AppInstance.GetActivatedEventArgs()?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask; }
            catch { return false; }
        }
    }

    private static bool IsOn(StartupTaskState s) => s is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;

    public static async Task<bool> IsOnAsync()
    {
        try { return IsOn((await StartupTask.GetAsync(TaskId)).State); }
        catch { return false; }
    }

    public static async Task<LoginResult> SetAsync(bool on)
    {
        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            if (on) return IsOn(await task.RequestEnableAsync()) ? LoginResult.Ok : LoginResult.Blocked;
            task.Disable();
            return IsOn(task.State) ? LoginResult.Failed : LoginResult.Ok;
        }
        catch { return LoginResult.Failed; }
    }
#else
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Hawwel";

    public static bool StartHidden => true; // مفيش طريقة نعرف بيها مين اللي فتحنا، فنبدأ في الـ tray

    public static Task<bool> IsOnAsync()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return Task.FromResult(k?.GetValue(RunName) is string);
    }

    public static Task<LoginResult> SetAsync(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue(RunName, false);
            return Task.FromResult(LoginResult.Ok);
        }
        catch { return Task.FromResult(LoginResult.Failed); }
    }
#endif
}
