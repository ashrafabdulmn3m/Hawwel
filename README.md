<p align="center">
  <img src="logo.png" width="140" alt="Hawwel logo">
</p>

<h1 align="center">Hawwel | حوّل</h1>

<p align="center">
  Typed in the wrong keyboard language? Select the text, press a shortcut, and it's fixed.<br>
  كتبت بالكيبورد الغلط؟ حدّد الكلام واضغط اختصار، ويتصلّح.
</p>

<p align="center">
  <a href="https://github.com/ashrafabdulmn3m/Hawwel/releases/download/win-v2.1.0/Hawwel-Setup.exe"><b>⬇️ Download Hawwel Windows</b></a>
  &nbsp;&nbsp;|&nbsp;&nbsp;
  <a href="https://github.com/ashrafabdulmn3m/Hawwel/releases/download/macos-v2.1.0/Hawwel-2.1.0.dmg"><b>⬇️ Download Hawwel MacOS</b></a>
  &nbsp;&nbsp;|&nbsp;&nbsp;
  <a href="https://github.com/ashrafabdulmn3m/Hawwel/releases/download/linux-v2.1.0/Hawwel-Linux.tar.gz"><b>⬇️ Download Hawwel Linux</b></a>
</p>

---

## What it does

Hawwel is a small app for **macOS, Windows and Linux** that converts text typed with the wrong keyboard layout between **English and Arabic**.

`lvpfh` → `مرحبا`  and  `مرحبا` → `lvpfh`

- Works in any app: browsers, Word, Notes, Photoshop and more.
- Nothing selected? Hawwel converts the last word.
- **Automatic conversion as you type (Beta):** type a word in the wrong layout, press Space or Enter, and Hawwel fixes it. Off by default: turn it on in Settings. On Linux it doesn't work in Chrome or apps built on it, like Slack: use the shortcut there.
- **Fix mixed text (Beta):** select a sentence and press `⌃⇧⌘K` on Mac or `Ctrl + Alt + Shift + K` on Windows and Linux. Only the words typed in the wrong layout are converted.
- Detects the direction automatically.
- Choose your own shortcut (default: `⌃K` on Mac, `Ctrl + Alt + K` on Windows and Linux).
- Optional menu bar / system tray icon and launch at login.
- Arabic and English interface, light/dark mode, an Activity tab with your conversion stats, an optional quiet sound, and (on Mac and Windows) switching the keyboard to the right language after converting.
- Works offline. No data is collected: stats stay on your computer and the text you convert is not saved. One exception: if you undo an automatic conversion, Hawwel remembers that word on your computer so it won't convert it again. The only network use is the optional update check.

## Download

| Platform | Download | Requirements |
|---|---|---|
| **Windows** | [**Download Hawwel Windows**](https://github.com/ashrafabdulmn3m/Hawwel/releases/download/win-v2.1.0/Hawwel-Setup.exe) (`Hawwel-Setup.exe`) | Windows 10 or 11, 64-bit |
| **macOS** | [**Download Hawwel MacOS**](https://github.com/ashrafabdulmn3m/Hawwel/releases/download/macos-v2.1.0/Hawwel-2.1.0.dmg) (`Hawwel-2.1.0.dmg`) | macOS 14 or later |
| **Linux** | [**Download Hawwel Linux**](https://github.com/ashrafabdulmn3m/Hawwel/releases/download/linux-v2.1.0/Hawwel-Linux.tar.gz) (`Hawwel-Linux.tar.gz`) | Python 3.9+, X11 or Wayland |

Older versions and release notes are on the [Releases page](https://github.com/ashrafabdulmn3m/Hawwel/releases).

Keyboards: on **macOS** it works with the **ABC or US** English layout and any **Arabic** layout (Arabic – PC is preferred). On **Windows** you need **English (US)** and **Arabic (101)** added in *Settings → Time & language → Language & region*. On **Linux** it uses the standard **Arabic (101)** layout.

---

## Install on Windows

1. Download [`Hawwel-Setup.exe`](https://github.com/ashrafabdulmn3m/Hawwel/releases/download/win-v2.1.0/Hawwel-Setup.exe) and run it.
2. Windows may show **"Windows protected your PC"**, because the installer isn't code-signed yet. Click **More info**, then **Run anyway**.
3. Click **Next** until **Install**. Leave **Launch Hawwel** checked, and choose whether it should start with Windows.
4. Hawwel runs in the **system tray** (the `^` arrow next to the clock). Click its icon to open the window and change the shortcut.
5. No special permission is needed on Windows.

To remove it: **Settings → Apps → Installed apps → Hawwel → Uninstall**.

## Install on macOS

1. Download [`Hawwel-2.1.0.dmg`](https://github.com/ashrafabdulmn3m/Hawwel/releases/download/macos-v2.1.0/Hawwel-2.1.0.dmg).
2. Open `Hawwel-2.1.0.dmg` and drag **Hawwel** to **Applications**.
3. Open it. macOS will warn that the app is from an unidentified developer, because this version isn't notarized by Apple yet.
4. Go to **System Settings → Privacy & Security**, scroll down and click **Open Anyway**.
5. If you don't see the button, run this in Terminal and open the app again:
```
   xattr -cr /Applications/Hawwel.app
```
6. In the Hawwel window, click **Enable** and turn Hawwel on under **Privacy & Security → Accessibility**. Then quit and reopen the app.

## Install on Linux

1. Download [`Hawwel-Linux.tar.gz`](https://github.com/ashrafabdulmn3m/Hawwel/releases/download/linux-v2.1.0/Hawwel-Linux.tar.gz) and extract it.
2. Run:
```
   bash Hawwel/packaging/install.sh
```
   It installs the tools Hawwel needs (`xdotool` and `xclip` on X11, or `wl-clipboard` and `ydotool` on Wayland; it asks for your password for this part only), then installs Hawwel for your user and adds it to your apps menu.
3. Open **Hawwel** from your apps menu.
4. **The shortcuts:** on **GNOME / Ubuntu** Hawwel sets them for you. On **KDE, XFCE and others**, open the **Shortcuts** tab, copy each command, and add it as a custom shortcut in your keyboard settings.

To update it: quit Hawwel, then do steps 1 to 3 again with the new version.

To remove it: `bash Hawwel/packaging/uninstall.sh`. More details in [HawwelLinux/README.md](HawwelLinux/README.md).

---

## Usage

1. Type something with the wrong layout.
2. Select it.
3. Press your shortcut (default `⌃K` on Mac, `Ctrl + Alt + K` on Windows and Linux).

You can change the shortcut from the Hawwel window.

## Why does it need Accessibility permission? (macOS)

To copy the selected text and paste the converted text into other apps, Hawwel sends the same keystrokes you would (⌘C and ⌘V). In Adobe apps it types the converted text directly instead. Your clipboard is restored right after.

On Windows and Linux it works the same way (Ctrl+C and Ctrl+V), but they don't ask for this permission.

If you turn on automatic conversion (Beta), Hawwel also follows what you are typing so it can fix it, and checks the words with your system's own dictionary (optional on Linux). On Linux it doesn't listen to your keyboard: it uses the desktop's accessibility service, the one screen readers use. What you type stays in your computer's memory. Nothing is sent, and the only words saved are the ones you undo, on your computer. It doesn't convert anything in terminals and code editors.

Password fields: macOS hides them from Hawwel. Windows and Linux don't, so automatic conversion checks each field with the system before converting in it. If it's a password field, or Hawwel can't tell, it forgets what was typed there and doesn't convert.

## Build from source

**macOS**

1. Clone the repo and open `HawwelMacOS/Hawwel.xcodeproj` in Xcode.
2. Select your own signing team under **Signing & Capabilities**.
3. Run with **⌘R**.

Built with SwiftUI and [KeyboardShortcuts](https://github.com/sindresorhus/KeyboardShortcuts).

**Windows**

1. Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
2. In the `HawwelWin` folder, run `dotnet run`.

Built with C# and WPF. The installer is built by GitHub Actions (see `.github/workflows/windows.yml`).

## Notes

- The Accessibility permission on macOS may need to be re-granted after updating the app.
- On Windows, Hawwel doesn't work inside apps running **as Administrator**, or inside **Terminal / CMD / PowerShell** (Ctrl+C there stops the running program instead of copying).
- On Linux with Wayland, don't press the shortcut in a terminal, for the same reason.
- Found a bug or a layout that doesn't work? [Open an issue](https://github.com/ashrafabdulmn3m/Hawwel/issues).
- The only network connection is the optional update check. Hawwel asks GitHub whether a newer release exists, and downloads it only when you press **Update**. On Linux it opens the release page instead, and you install the new version yourself. This check is on by default and can be turned off with **"Check for updates automatically"** in the Hawwel window (you can still check manually). Nothing is sent except the normal information of an HTTPS request (such as your IP address).

## License

MIT. See [LICENSE](LICENSE).
