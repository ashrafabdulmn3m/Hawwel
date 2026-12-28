using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Hawwel;

/// <summary>كل ميزة ليها اختصار خاص بيها</summary>
public enum Shortcut { Flip, FixMixed }

public partial class App : Application
{
    public static new App Current => (App)Application.Current;

    public Settings Settings { get; private set; } = null!;
    public Engine Engine { get; private set; } = null!;
    public Stats Stats { get; private set; } = null!;
    /// <summary>الاختصار متسجّل؟ (false لو برنامج تاني واخده)</summary>
    public bool HotkeyOk { get; private set; }
    /// <summary>اختصار تصليح الكلام المخلوط متسجّل؟ (true لو الميزة مقفولة أصلاً)</summary>
    public bool FixHotkeyOk { get; private set; } = true;
    public event Action? HotkeyChanged;
    /// <summary>الـ installer لو اتنزّل في الخلفية (نزّل وثبّت تلقائياً)</summary>
    public string? DownloadedInstaller { get; private set; }
    public bool Quitting { get; private set; }

    private HotkeyService _hotkey = null!, _fixHotkey = null!;
    private AutoConvert _autoConvert = null!;
    private Forms.NotifyIcon _tray = null!;
    private MainWindow _window = null!;
    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private DispatcherTimer? _updateTimer;

    /// <summary>الإصدار الأحدث لو موجود، وإلا null.</summary>
    public UpdateInfo? PendingUpdate { get; private set; }
    public event Action? UpdateChanged;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // نسخة واحدة بس. لو اتفتح تاني نطلّع النافذة بتاعة الأولى (زي applicationShouldHandleReopen)
        _mutex = new Mutex(true, @"Local\Hawwel.SingleInstance", out bool first);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Hawwel.Show");
        if (!first)
        {
            _showEvent.Set();
            Shutdown();
            return;
        }
        new Thread(() =>
        {
            while (_showEvent.WaitOne())
            {
                if (Quitting) break;
                Dispatcher.BeginInvoke(new Action(ShowWindow));
            }
        }) { IsBackground = true }.Start();

        Settings = Settings.Load();
        if (string.IsNullOrEmpty(Settings.Language))
        {
            Settings.Language = Loc.DefaultLanguage(Settings.HasLaunchedBefore);
            Settings.Save();
        }
        Loc.I.Lang = Settings.Language;
        Theme.Init(Settings); // لازم قبل ما النافذة تتعمل
        Stats = Stats.Load();
        Engine = new Engine(Stats, Settings);

        _hotkey = new HotkeyService();
        _hotkey.Pressed += Engine.Run;
        _fixHotkey = new HotkeyService();
        _fixHotkey.Pressed += Engine.RunFixMixed;
        HotkeyOk = Register(Shortcut.Flip);
        FixHotkeyOk = Register(Shortcut.FixMixed);

        _autoConvert = new AutoConvert(Settings, OnAutoConverted);
        Engine.Flipped += _autoConvert.NoteManualFlip;
        if (Settings.AutoConvert) _autoConvert.Start();

        BuildTray();
        _window = new MainWindow();

        bool firstRun = !Settings.HasLaunchedBefore;
        Settings.HasLaunchedBefore = true;
        Settings.Save();

        // مش أول مرة والـ tray شغّال: نفضل مخفيين في الـ tray
        if (firstRun || !Settings.ShowTray || !LoginItem.StartHidden) ShowWindow();

        StartUpdateChecks();
    }

    // ---- النافذة ----

    public void ShowWindow()
    {
        _window.RefreshControls();
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;  // نجيبها قدّام
        _window.Topmost = false;
        _window.Focus();
    }

    // ---- التحديثات ----

    private async void StartUpdateChecks()
    {
        if (!Updater.Enabled) return;
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(12) };
        _updateTimer.Tick += async (_, _) => { if (Settings.AutoCheckUpdates) await CheckForUpdateAsync(false); };
        _updateTimer.Start();

        await Task.Delay(TimeSpan.FromSeconds(8)); // نسيب التطبيق يفتح الأول
        if (Settings.AutoCheckUpdates) await CheckForUpdateAsync(false);
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(bool userInitiated)
    {
        if (!Updater.Enabled) return UpdateCheckResult.UpToDate;
        try
        {
            var info = await Updater.CheckAsync();
            Settings.LastUpdateCheck = DateTime.Now;
            Settings.Save();
            if (info?.Version != PendingUpdate?.Version) DownloadedInstaller = null;
            PendingUpdate = info;
            UpdateChanged?.Invoke();
            if (info == null) return UpdateCheckResult.UpToDate;

            // نزّل وثبّت تلقائياً: بننزّله في الخلفية، والمستخدم يختار امتى يعيد التشغيل
            if (Settings.AutoInstallUpdates && DownloadedInstaller == null)
            {
                try
                {
                    DownloadedInstaller = await Updater.DownloadAsync(info);
                    UpdateChanged?.Invoke();
                }
                catch { /* هيتنزّل لما يدوس "حدّث دلوقتي" */ }
            }

            // إشعار مرة واحدة بس لكل إصدار (إلا لو المستخدم هو اللي طلب الفحص)
            var v = info.Version.ToString();
            if (!userInitiated && Settings.LastNotifiedUpdate != v)
            {
                Settings.LastNotifiedUpdate = v;
                Settings.Save();
                if (Settings.ShowTray)
                    _tray.ShowBalloonTip(10000, "Hawwel", Loc.F("tray.balloon", v), Forms.ToolTipIcon.Info);
            }
            return UpdateCheckResult.Available;
        }
        catch
        {
            return UpdateCheckResult.Failed; // مفيش نت أو GitHub مش متاح: ما نزعجش المستخدم
        }
    }

    // ---- الاختصارات ----

    public (uint Modifiers, uint Vk) KeysOf(Shortcut s) => s == Shortcut.Flip
        ? (Settings.HotkeyModifiers, Settings.HotkeyVk)
        : (Settings.FixHotkeyModifiers, Settings.FixHotkeyVk);

    private HotkeyService ServiceOf(Shortcut s) => s == Shortcut.Flip ? _hotkey : _fixHotkey;

    /// <summary>بيسجّل الاختصار الحالي. false لو برنامج تاني واخده.</summary>
    private bool Register(Shortcut s)
    {
        if (s == Shortcut.FixMixed && !Settings.FixMixed)
        {
            _fixHotkey.Unregister();
            return true;
        }
        var (modifiers, vk) = KeysOf(s);
        return ServiceOf(s).Register(modifiers, vk);
    }

    /// <summary>false لو الاختصار مشغول (من برنامج تاني، أو من الاختصار التاني بتاع Hawwel)</summary>
    public bool TrySetHotkey(Shortcut s, uint modifiers, uint vk)
    {
        var other = s == Shortcut.Flip ? Shortcut.FixMixed : Shortcut.Flip;
        bool free = KeysOf(other) != (modifiers, vk) && ServiceOf(s).Register(modifiers, vk);
        if (free)
        {
            if (s == Shortcut.Flip) (Settings.HotkeyModifiers, Settings.HotkeyVk) = (modifiers, vk);
            else (Settings.FixHotkeyModifiers, Settings.FixHotkeyVk) = (modifiers, vk);
            Settings.Save();
        }
        ResumeHotkeys(); // لو مشغول بنرجّع القديم
        return free;
    }

    public void ResetHotkeys()
    {
        var d = new Settings();
        (Settings.HotkeyModifiers, Settings.HotkeyVk) = (d.HotkeyModifiers, d.HotkeyVk);
        (Settings.FixHotkeyModifiers, Settings.FixHotkeyVk) = (d.FixHotkeyModifiers, d.FixHotkeyVk);
        Settings.Save();
        PauseHotkeys(); // علشان واحد فيهم ما يبقاش واخد اختصار التاني
        ResumeHotkeys();
    }

    public void PauseHotkeys()
    {
        _hotkey.Unregister();
        _fixHotkey.Unregister();
    }

    public void ResumeHotkeys()
    {
        bool ok = Register(Shortcut.Flip), fixOk = Register(Shortcut.FixMixed);
        if (ok == HotkeyOk && fixOk == FixHotkeyOk) return;
        HotkeyOk = ok;
        FixHotkeyOk = fixOk;
        HotkeyChanged?.Invoke();
    }

    // ---- الميزات التجريبية (بيتا) ----

    public void SetFixMixed(bool on)
    {
        Settings.FixMixed = on;
        Settings.Save();
        ResumeHotkeys();
    }

    /// <summary>false لو ويندوز رفض نسمع الكيبورد</summary>
    public bool SetAutoConvert(bool on)
    {
        bool ok = !on || _autoConvert.Start();
        if (!on) _autoConvert.Stop();
        Settings.AutoConvert = on && ok;
        Settings.Save();
        return ok;
    }

    private async void OnAutoConverted(AutoPlanner.Change change, string? process)
    {
        if (Settings.PlaySound) ConvertSound.Play();
        // كارت "جرّب هنا" ما بيتحسبش في الإحصائيات
        if (string.Equals(process, System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase)) return;
        var name = await Task.Run(() => Engine.AppDisplayName(process));
        Stats.Record(string.Join(" ", change.From).Length, change.ToArabic, name);
    }

    /// <summary>بعد "رجّع كل الإعدادات"</summary>
    public void ApplySettingsAfterReset()
    {
        PauseHotkeys();
        ResumeHotkeys();
        SetAutoConvert(Settings.AutoConvert);
        SetTrayVisible(Settings.ShowTray);
    }

    // ---- System Tray (بديل MenuBarExtra) ----

    private void BuildTray()
    {
        var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/tray.ico")).Stream;
        // لوجو Hawwel المختصر (ح + P) بالأزرق؛ الملف فيه كذا مقاس، ونختار المقاس اللي الـ tray محتاجه
        _tray = new Forms.NotifyIcon
        {
            Icon = new Icon(iconStream, Forms.SystemInformation.SmallIconSize),
            Visible = Settings.ShowTray
        };
        BuildTrayMenu();
        Loc.I.LanguageChanged += BuildTrayMenu;
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
        _tray.MouseClick += (_, ev) => { if (ev.Button == Forms.MouseButtons.Left) ShowWindow(); };
    }

    /// <summary>منيو الـ tray بلغة الواجهة</summary>
    private void BuildTrayMenu()
    {
        var menu = new Forms.ContextMenuStrip
        {
            RightToLeft = Loc.I.IsArabic ? Forms.RightToLeft.Yes : Forms.RightToLeft.No
        };
        menu.Items.Add(Loc.T("menu.convert"), null, async (_, _) =>
        {
            await Task.Delay(350); // نسيب الفوكس يرجع للبرنامج اللي كنت فيه
            Engine.Run();
        });
        menu.Items.Add(Loc.T("menu.open"), null, (_, _) => ShowWindow());
        if (Updater.Enabled)
        {
            menu.Items.Add(Loc.T("menu.update"), null, async (_, _) =>
            {
                ShowWindow();
                await CheckForUpdateAsync(userInitiated: true);
            });
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Loc.T("menu.quit"), null, (_, _) => Quit());
        var old = _tray.ContextMenuStrip;
        _tray.ContextMenuStrip = menu;
        old?.Dispose();
        _tray.Text = Loc.T("tray.tooltip");
    }

    public void SetTrayVisible(bool visible)
    {
        Settings.ShowTray = visible;
        Settings.Save();
        _tray.Visible = visible;
    }

    public void Quit()
    {
        Quitting = true;
        _tray.Visible = false;
        _tray.Dispose();
        _hotkey.Dispose();
        _fixHotkey.Dispose();
        _autoConvert.Stop();
        _showEvent?.Set(); // يفكّ الـ thread المستني
        Shutdown();
    }
}
