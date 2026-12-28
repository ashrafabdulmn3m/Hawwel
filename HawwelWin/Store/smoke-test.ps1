# بيجرّب نسخة الستور على جهاز GitHub Actions: يسجّلها، يفتحها، يحوّل كلام في Notepad، يختبر "شغّل مع بداية الجهاز"، ويصوّر الشاشات.
# بيشيل البرنامج في الآخر، فمتشغّلوش على جهاز عليه نسخة بتستخدمها.
param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
$family = 'AshrafAbdulmonem.Hawwel_j5pbg64tb4qzm'
$App = (Resolve-Path $App).Path
New-Item $Shots -ItemType Directory -Force | Out-Null
$Shots = (Resolve-Path $Shots).Path

Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class Win {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadKeyboardLayout(string id, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, StringBuilder text);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out Rect value, int size);
    public struct Rect { public int Left, Top, Right, Bottom; }
    public static bool IsEnglish(IntPtr h) { return ((long)GetKeyboardLayout(GetWindowThreadProcessId(h, IntPtr.Zero)) & 0xFFFF) == 0x409; }
    public static void Key(byte vk, bool up) { keybd_event(vk, (byte)MapVirtualKey(vk, 0), up ? 2u : 0u, UIntPtr.Zero); }
}
'@

function Wait-Window([string]$name) {
    foreach ($i in 1..40) {
        Start-Sleep -Milliseconds 500
        $p = Get-Process $name -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
        if ($p) { return $p }
    }
    throw "$name did not show its window"
}
function Open-App {
    Start-Process "shell:AppsFolder\$family!Hawwel"
    Wait-Window 'Hawwel'
}
function Find([string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), $id
    $script:window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Click-At([int]$x, [int]$y) {
    [void][Win]::SetCursorPos($x, $y)
    [Win]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [Win]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 900
}
function Click([string]$id) {
    $e = Find $id
    if (-not $e) { throw "$id is not in the window" }
    $r = $e.Current.BoundingRectangle
    Click-At ($r.X + $r.Width / 2) ($r.Y + $r.Height / 2)
}
function Is-On([string]$id) {
    (Find $id).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On'
}
function Shot([string]$name) {
    [void][Win]::SetCursorPos(0, 0); Start-Sleep -Milliseconds 300
    # حدود النافذة اللي باينة بس (9 = DWMWA_EXTENDED_FRAME_BOUNDS)، من غير الهامش الشفاف اللي حواليها
    $r = New-Object Win+Rect
    [void][Win]::DwmGetWindowAttribute([IntPtr]$script:window.Current.NativeWindowHandle, 9, [ref]$r, 16)
    $bmp = New-Object System.Drawing.Bitmap ($r.Right - $r.Left), ($r.Bottom - $r.Top)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
    $bmp.Save("$Shots\$name.png"); $g.Dispose(); $bmp.Dispose()
}
function Use-Window($process) {
    [void][Win]::SetWindowPos($process.MainWindowHandle, [IntPtr](-1), 40, 20, 1120, 800, 0x40)
    [void][Win]::SetForegroundWindow($process.MainWindowHandle)
    $script:window = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    Start-Sleep -Seconds 1
}
function Assert([bool]$ok, [string]$what) {
    if (-not $ok) { throw "FAILED: $what" }
    Write-Host "ok  $what"
}

# ---- الكتابة: نفس ضغطات الكيبورد الحقيقي ----
$ctrl = 0x11; $alt = 0x12
function Press([int[]]$keys) {
    foreach ($k in $keys) { [Win]::Key($k, $false); Start-Sleep -Milliseconds 30 }
    [array]::Reverse($keys)
    foreach ($k in $keys) { [Win]::Key($k, $true); Start-Sleep -Milliseconds 30 }
}
function Type-Keys([string]$keys) {
    foreach ($c in $keys.ToUpperInvariant().ToCharArray()) {
        Press $(if ($c -eq ';') { 0xBA } else { [int]$c })
        Start-Sleep -Milliseconds 60
    }
}
function Flip { Press $ctrl, $alt, 0x4B; Start-Sleep -Milliseconds 1500 }   # Ctrl+Alt+K

function Use-Notepad {
    [void][Win]::SetWindowPos($script:notepad.MainWindowHandle, [IntPtr](-1), 200, 150, 800, 500, 0x40)
    Click-At 600 400
    # كل تجربة بتبدأ والكيبورد إنجليزي (0x50 = WM_INPUTLANGCHANGEREQUEST) والصفحة فاضية
    [void][Win]::PostMessage($script:notepad.MainWindowHandle, 0x50, [IntPtr]::Zero, [Win]::LoadKeyboardLayout('00000409', 0))
    foreach ($i in 1..10) { if ([Win]::IsEnglish($script:notepad.MainWindowHandle)) { break }; Start-Sleep -Milliseconds 200 }
    if (-not [Win]::IsEnglish($script:notepad.MainWindowHandle)) { throw 'the keyboard did not switch to English' }
    Press $ctrl, 0x41; Press 0x2E
    Click-At 600 400
}
function Notepad-Text {
    $edit = [Win]::FindWindowEx($script:notepad.MainWindowHandle, [IntPtr]::Zero, 'Edit', $null)
    if ($edit -eq [IntPtr]::Zero) { throw 'Notepad has no text field' }
    $text = New-Object System.Text.StringBuilder 1000
    [void][Win]::SendMessage($edit, 0x0D, [IntPtr]1000, $text)   # WM_GETTEXT
    $text.ToString().Trim()
}
function Has-Text([string]$want) {
    foreach ($i in 1..12) {
        $text = Notepad-Text
        if ($text -ceq $want) { return $true }
        Start-Sleep -Milliseconds 250
    }
    Write-Host "    Notepad has '$text', expected '$want'"
    $false
}

Add-AppxPackage -Register "$App\AppxManifest.xml"
$package = Get-AppxPackage AshrafAbdulmonem.Hawwel
try {
    Assert ($package.PackageFamilyName -eq $family) "package identity is $family"
    $p = Open-App
    Assert ($p.Path -like "$App\*") 'runs from the package folder'

    # التحويل نفسه، في برنامج تاني
    Start-Process notepad
    $script:notepad = Wait-Window 'notepad'
    Use-Notepad
    Type-Keys 'lvpfh'; Flip
    Assert (Has-Text 'مرحبا') 'the shortcut converts the last word'
    Flip
    Assert (Has-Text 'lvpfh') 'the shortcut converts it back'
    Press $ctrl, 0x41; Flip
    Assert (Has-Text 'مرحبا') 'the shortcut converts selected text'

    Use-Window $p
    Click 'NavSettings'; Click 'AutoConvertCheck'
    Assert (Is-On 'AutoConvertCheck') 'automatic conversion turns on'
    # أول كلمة بتتحوّل وبتغيّر لغة الكيبورد، فالتانية بتتكتب عربي لوحدها. بنعيد لو أول مرة كانت بطيئة على الجهاز ده.
    $converted = $false
    foreach ($try in 1..3) {
        Use-Notepad
        Type-Keys 'hgsghl '; Start-Sleep -Milliseconds 500; Type-Keys 'ugd;l'
        if (Has-Text 'السلام عليكم') { Write-Host "    worked on try $try"; $converted = $true; break }
    }
    Assert $converted 'words are converted while typing'
    Stop-Process -Id $notepad.Id -Force

    Use-Window $p
    foreach ($lang in 'En', 'Ar') {
        $l = $lang.ToLower()
        Click 'NavSettings'; Click "Lang$lang"
        Click 'NavHome'; Click 'TryReset'; Flip; Shot "$l-converted"
        Click 'TryReset'; Shot "$l-home"
        foreach ($tab in 'Shortcuts', 'Activity', 'Settings', 'About') { Click "Nav$tab"; Shot "$l-$($tab.ToLower())" }
    }

    # الحجم اللي البرنامج بيفتح بيه: نتأكد إن مفيش كلام مقصوص
    [void][Win]::SetWindowPos($p.MainWindowHandle, [IntPtr](-1), 40, 20, 796, 600, 0x40)
    Start-Sleep -Seconds 1
    foreach ($tab in 'Home', 'Activity') { Click "Nav$tab"; Shot "ar-$($tab.ToLower())-small" }
    Use-Window $p

    Click 'NavSettings'
    Assert (-not (Find 'AutoUpdateCheck')) 'update settings are hidden'
    Assert (-not (Is-On 'LaunchCheck')) 'launch at login starts off'
    Click 'LaunchCheck'; Start-Sleep -Seconds 1
    Shot 'login-on'
    Assert (Is-On 'LaunchCheck') 'launch at login turns on'
    Click 'LaunchCheck'; Start-Sleep -Seconds 1
    Assert (-not (Is-On 'LaunchCheck')) 'launch at login turns off'

    Stop-Process -Id $p.Id -Force; Start-Sleep -Seconds 2
    $p = Open-App
    Assert ($p.MainWindowHandle -ne 0) 'opening it again from Start shows the window'
    Use-Window $p
    Click 'NavSettings'
    Assert ((Find 'LangAr').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) 'settings are kept after closing'
    Stop-Process -Id $p.Id -Force
}
catch {
    # صورة للشاشة كلها عشان نعرف وقفت فين
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen(0, 0, 0, 0, $bmp.Size)
    $bmp.Save("$Shots\failed.png")
    throw
}
finally {
    Get-Process Hawwel -ErrorAction SilentlyContinue | Where-Object Path -like "$App\*" | Stop-Process -Force
    if ($notepad) { Stop-Process -Id $notepad.Id -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 1
    Remove-AppxPackage $package.PackageFullName
}
