#!/usr/bin/env bash
# بيشيل Hawwel (الإعدادات والإحصائيات بتفضل في ~/.config/hawwel و ~/.local/state/hawwel)
set -eu
pkill -f "python -m hawwel" 2>/dev/null || true
rm -rf "$HOME/.local/share/hawwel" "$HOME/.local/bin/hawwel" \
       "$HOME/.local/share/applications/hawwel.desktop" \
       "$HOME/.local/share/icons/hicolor/256x256/apps/hawwel.png" \
       "$HOME/.config/autostart/hawwel.desktop"
# الاختصارات في GNOME
if command -v gsettings >/dev/null; then
  KEY=org.gnome.settings-daemon.plugins.media-keys
  for NAME in hawwel hawwel-fix; do
    P=/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/$NAME/
    LIST=$(gsettings get $KEY custom-keybindings 2>/dev/null | sed "s|'$P'||; s|, ,|,|; s|\[, |[|; s|, \]|]|")
    gsettings set $KEY custom-keybindings "$LIST" 2>/dev/null || true
    gsettings reset-recursively "$KEY.custom-keybinding:$P" 2>/dev/null || true
  done
  # التحويل التلقائي كان شغّال، وHawwel هو اللي شغّل خدمة الـ accessibility: نقفلها، إلا لو قارئ الشاشة بيستخدمها
  if grep -qs '"turned_on_accessibility": true' "${XDG_CONFIG_HOME:-$HOME/.config}/hawwel/settings.json" \
     && [ "$(gsettings get org.gnome.desktop.a11y.applications screen-reader-enabled 2>/dev/null)" != "true" ]; then
    gsettings set org.gnome.desktop.interface toolkit-accessibility false 2>/dev/null || true
  fi
fi
echo "Hawwel removed."
