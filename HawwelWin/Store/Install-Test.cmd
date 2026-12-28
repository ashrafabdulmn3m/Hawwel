@echo off
rem Installs this Store build of Hawwel for testing on this PC. Needs Developer Mode.
rem Keep this folder in place while testing. To remove it: Settings, Apps, Installed apps, Hawwel, Uninstall.
cd /d "%~dp0"
taskkill /IM Hawwel.exe /F >nul 2>&1
powershell -NoProfile -Command "$ErrorActionPreference = 'Stop'; Add-AppxPackage -Register .\AppxManifest.xml"
if errorlevel 1 (
  echo.
  echo Could not install. Turn on Developer Mode in Settings, search for "developer", then run this again.
  pause
  exit /b 1
)
start "" shell:AppsFolder\AshrafAbdulmonem.Hawwel_j5pbg64tb4qzm!Hawwel
