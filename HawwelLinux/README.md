# Hawwel for Linux | حوّل للينكس

Fix text typed with the wrong keyboard layout (Arabic ⇄ English): select it, press your shortcut, done.
Same design and features as the Mac and Windows versions, in Arabic and English.

- **Nothing selected?** The shortcut converts the last word before the cursor. You can turn this off in Settings.
- **Fix mixed text (Beta):** select a sentence and press `Ctrl+Alt+Shift+K`. Only the words typed in the wrong
  layout are converted.
- **Automatic conversion as you type (Beta):** type a word in the wrong layout, press Space or start a new line,
  and Hawwel fixes it. Off by default: turn it on in Settings. [How it works and where](#automatic-conversion-beta).

## Install

1. Download `Hawwel-Linux.tar.gz` from the [Releases page](https://github.com/ashrafabdulmn3m/Hawwel/releases) and extract it.
2. Run:
   ```bash
   bash Hawwel/packaging/install.sh
   ```
   It installs the tools Hawwel needs (it asks for your password for that part only),
   then installs Hawwel for your user in `~/.local/share/hawwel` and adds it to your apps menu.
3. Open **Hawwel** from your apps menu.

To remove it: `bash Hawwel/packaging/uninstall.sh`

## The shortcuts

Linux desktops don't let apps grab a global shortcut directly (especially on Wayland), so each shortcut
runs a command that tells the running app what to do:

| Feature | Default shortcut | Command |
|---|---|---|
| Flip text | `Ctrl+Alt+K` | `hawwel --convert` |
| Fix mixed text (Beta) | `Ctrl+Alt+Shift+K` | `hawwel --fix` |

- **GNOME / Ubuntu:** Hawwel sets the shortcuts for you, and you can change them from the app.
- **KDE, XFCE, Cinnamon and others:** open the **Shortcuts** tab, copy each command, and add it as a custom
  shortcut in your keyboard settings.

## What it needs

| Session | Tools |
|---|---|
| X11 | `xdotool`, `xclip` |
| Wayland | `wl-clipboard`, `ydotool` (its service must be running: `systemctl --user enable --now ydotool`) |

The **Home** tab checks this and gives you the exact install command if something is missing.

On Wayland, apps can't see which window is in front. So "Top apps" in Activity only counts automatic conversions
there. And Hawwel can't tell that you are in a terminal, so don't press the shortcut in one: it sends `Ctrl+C`, which
stops the running command. On X11 terminals work fine: select the text first.

## Automatic conversion (Beta)

Hawwel doesn't listen to your keyboard on Linux. It uses the desktop's accessibility service (AT-SPI, the one screen
readers use), which tells it when the text in a field changes. That works on both X11 and Wayland.

- **Where it works:** apps that let the accessibility service edit their text, which is most GTK and Qt apps, Firefox
  and LibreOffice.
- **Where it doesn't:** Chrome, and apps built on it like Slack and Discord. Use the shortcut there.
- **On purpose, never:** password fields, terminals, code editors, password managers and remote desktops. If Hawwel
  can't tell what a field is, it leaves it alone.
- If it doesn't work in an app that was already open when you turned it on, close that app and open it again.
- **Not what you wanted?** Press the normal shortcut right away. The word goes back, and Hawwel won't convert it again.
- Turning it on can also turn on your desktop's accessibility setting (`toolkit-accessibility` on GNOME). If Hawwel
  turned it on, it turns it off again when you switch the feature off, unless a screen reader is on.

A spelling dictionary is optional and makes it more accurate. Hawwel uses the system's Enchant library with whatever
Arabic and English dictionaries you have, for example `sudo apt install libenchant-2-2 hunspell-ar hunspell-en-us`.

## Privacy

Everything stays on your computer. While automatic conversion is on, Hawwel keeps what you are typing now in memory
only. The only words it saves are the ones you undo, in `~/.config/hawwel/learned-words.json`. The only network use is
the optional update check.

## Run from source

```bash
python3 -m venv .venv && .venv/bin/pip install -r requirements.txt
.venv/bin/python -m hawwel
```

Tests: `.venv/bin/python -m unittest discover tests` (without the requirements, the tests that need them are skipped)
