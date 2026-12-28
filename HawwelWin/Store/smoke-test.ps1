# بيجرّب نسخة الستور على جهاز GitHub Actions: يسجّلها، يفتحها، يصوّر الشاشات، ويختبر "شغّل مع بداية الجهاز".
# بيشيل البرنامج في الآخر، فمتشغّلوش على جهاز عليه نسخة بتستخدمها.
param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Shots)
$ErrorActionPreference = 'Stop'
$family = 'AshrafAbdulmonem.Hawwel_j5pbg64tb4qzm'
$App = (Resolve-Path $App).Path
New-Item $Shots -ItemType Directory -Force | Out-Null
$Shots = (Resolve-Path $Shots).Path

Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
}
'@

function Open-App {
    Start-Process "shell:AppsFolder\$family!Hawwel"
    foreach ($i in 1..40) {
        Start-Sleep -Milliseconds 500
        $p = Get-Process Hawwel -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
        if ($p) { return $p }
    }
    throw 'Hawwel did not show its window'
}
function Find([string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), $id
    $script:window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Click([string]$id) {
    $e = Find $id
    if (-not $e) { throw "$id is not in the window" }
    $r = $e.Current.BoundingRectangle
    [void][Win]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))
    [Win]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [Win]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 900
}
function Is-On([string]$id) {
    (Find $id).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On'
}
function Shot([string]$name) {
    $r = $script:window.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size)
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

Add-AppxPackage -Register "$App\AppxManifest.xml"
$package = Get-AppxPackage AshrafAbdulmonem.Hawwel
try {
    Assert ($package.PackageFamilyName -eq $family) "package identity is $family"
    $p = Open-App
    Assert ($p.Path -like "$App\*") 'runs from the package folder'
    Use-Window $p

    foreach ($lang in 'En', 'Ar') {
        Click 'NavSettings'; Click "Lang$lang"
        foreach ($tab in 'Home', 'Shortcuts', 'Activity', 'Settings', 'About') { Click "Nav$tab"; Shot "$($lang.ToLower())-$($tab.ToLower())" }
    }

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
    Start-Sleep -Seconds 1
    Remove-AppxPackage $package.PackageFullName
}
