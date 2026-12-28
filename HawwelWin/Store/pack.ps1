# بيبني ملف مايكروسوفت ستور على ويندوز:  Store\pack.ps1 -Version 2.1.0
# الناتج جوه bin\store: ملف Hawwel-Store.msix (للرفع) وفولدر app (للتجربة بـ Install-Test.cmd)
param([Parameter(Mandatory)][ValidatePattern('^[1-9]\d*\.\d+\.\d+$')][string]$Version)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
$out  = Join-Path $root 'bin\store'
$app  = Join-Path $out 'app'
$pri  = Join-Path $out 'pri'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item $pri -ItemType Directory -Force | Out-Null

function Run([string]$exe, [string[]]$arguments) {
    & $exe @arguments
    if ($LASTEXITCODE) { throw "$(Split-Path $exe -Leaf) failed with exit code $LASTEXITCODE" }
}

Run 'dotnet' @('publish', "$root\HawwelWin.csproj", '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:Store=true', "-p:Version=$Version", '-p:DebugType=none', '-o', $app)

# الستور بيطلب إن الجزء الرابع من الرقم يفضل 0
$manifest = [IO.File]::ReadAllText("$PSScriptRoot\AppxManifest.xml").Replace('Version="0.0.0.0"', "Version=`"$Version.0`"")
[IO.File]::WriteAllText("$app\AppxManifest.xml", $manifest)
Copy-Item "$PSScriptRoot\Assets" $app -Recurse
Copy-Item "$PSScriptRoot\Assets" $pri -Recurse

$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName

# resources.pri بيخلّي ويندوز يختار مقاس الأيقونة المناسب. لازم كله في ملف واحد، فبنشيل التقسيم من الإعدادات.
$config = Join-Path $out 'priconfig.xml'
Run "$sdk\makepri.exe" @('createconfig', '/cf', $config, '/dq', 'en-US', '/o')
$xml = [xml](Get-Content $config -Raw)
$split = $xml.SelectSingleNode('//packaging')
if ($split) { [void]$split.ParentNode.RemoveChild($split) }
$xml.Save($config)
Run "$sdk\makepri.exe" @('new', '/pr', $pri, '/cf', $config, '/mn', "$app\AppxManifest.xml", '/of', "$app\resources.pri", '/o')
if (@(Get-ChildItem "$app\resources*.pri").Count -ne 1) { throw 'makepri split the resources into several files' }

# makeappx بيراجع الـ manifest كمان. التوقيع بيعمله الستور نفسه.
Run "$sdk\makeappx.exe" @('pack', '/d', $app, '/p', "$out\Hawwel-Store.msix", '/o')
Copy-Item "$PSScriptRoot\Install-Test.cmd" $app
