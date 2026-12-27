"""التطبيق: نسخة واحدة بس، الـ tray، والأوامر اللي جاية من "hawwel --convert"."""

from __future__ import annotations

import os
import threading
import time

from PySide6.QtCore import QObject, Qt, QTimer, Signal
from PySide6.QtGui import QFont, QGuiApplication, QIcon
from PySide6.QtNetwork import QLocalServer
from PySide6.QtWidgets import QApplication, QMenu, QSystemTrayIcon

from . import auto_convert, engine, i18n, shortcuts, system, theme, ui, updater
from .i18n import T
from .paths import DATA_DIR, socket_path
from .settings import Settings, set_launch_at_login
from .stats import Stats


class HawwelApp(QObject):
    # من الـ threads للـ main thread: نتيجة فحص التحديث، وأخبار التحويل التلقائي
    _update_done = Signal(str, object)
    _auto_converted = Signal(object, object)
    _auto_state_changed = Signal(str, bool)

    def __init__(self, qapp: QApplication, background: bool = False, run_on_start: str | None = None):
        """run_on_start: الاختصار اللي فتح البرنامج (shortcuts.FLIP أو shortcuts.FIX_MIXED)"""
        super().__init__()
        self.qapp = qapp
        self.quitting = False
        self.pending_update: tuple[str, str] | None = None
        self._update_cb = None
        self._update_done.connect(self._on_update_done)

        self.settings = Settings.load()
        i18n.set_language(self.settings.language)
        self.stats = Stats()
        self.engine = engine.Engine(self.stats, self.settings)
        self.engine.finished.connect(self._on_engine_finished)

        self.auto_state = auto_convert.OFF
        self._auto_converted.connect(self._on_auto_converted)
        self._auto_state_changed.connect(self._on_auto_state)
        self.auto = auto_convert.AutoConvert(self._auto_converted.emit, self._auto_state_changed.emit)
        self.engine.on_flip = self.auto.note_manual_flip

        qapp.setApplicationName("Hawwel")
        qapp.setDesktopFileName("hawwel")
        qapp.setWindowIcon(QIcon(str(DATA_DIR / "logo.png")))
        f = QFont()
        f.setFamilies(theme.FONT_FAMILIES)
        qapp.setFont(f)

        self._start_server()
        self.window = None
        self.apply_theme()  # الألوان لازم تبقى جاهزة قبل ما النافذة تتبني
        self.window = ui.MainWindow(self)
        self.window.apply_colors()
        self._build_tray()
        hints = QGuiApplication.styleHints()
        if hasattr(hints, "colorSchemeChanged"):
            hints.colorSchemeChanged.connect(lambda *_: self.settings.theme == "system" and self.apply_theme())

        # على GNOME: نظبط الاختصارات في إعدادات الديسكتوب لو مش متظبطة
        if self._apply_missing():
            self.window.refresh_all()

        if self.settings.auto_convert:
            self._start_auto()

        first_run = not self.settings.has_launched_before
        self.settings.has_launched_before = True
        self.settings.save()
        if first_run or not background or not self.tray_available():
            self.show_window()

        # التحديثات: بعد 8 ثواني، وبعدين كل 12 ساعة
        self._update_timer = QTimer(self)
        self._update_timer.timeout.connect(lambda: self.settings.auto_check_updates and self.check_updates())
        self._update_timer.start(12 * 3600 * 1000)
        QTimer.singleShot(8000, lambda: self.settings.auto_check_updates and self.check_updates())

        if run_on_start:
            QTimer.singleShot(300, lambda: self.run_shortcut(run_on_start))

    # ---------- نسخة واحدة + أوامر من "hawwel --convert" ----------

    def _start_server(self) -> None:
        path = socket_path()
        QLocalServer.removeServer(path)  # socket قديم من مرة قفلت غلط
        self.server = QLocalServer(self)
        self.server.newConnection.connect(self._on_connection)
        if not self.server.listen(path):
            print("Hawwel: couldn't listen on", path, self.server.errorString())

    def _on_connection(self) -> None:
        conn = self.server.nextPendingConnection()
        if conn is None:
            return

        def read():
            cmd = bytes(conn.readAll()).decode(errors="ignore").strip()
            conn.disconnectFromServer()
            if cmd in (shortcuts.FLIP, shortcuts.FIX_MIXED):
                self.run_shortcut(cmd)
            elif cmd == "show":
                self.show_window()

        if conn.bytesAvailable():
            read()
        else:
            conn.readyRead.connect(read)

    def run_shortcut(self, which: str) -> None:
        if self.window.recording:
            self.window.record(self.shortcut(which))  # بيسجّل اختصار جديد، وداس واحد من بتوعنا
            return
        if which == shortcuts.FIX_MIXED and not self.settings.fix_mixed:
            return  # الميزة مقفولة، بس الاختصار لسه في إعدادات الديسكتوب (اللي بيتظبط يدوي)
        # لو الاختصار اتداس وإحنا في خانة "جرّب هنا" ما نحسبهاش في الإحصائيات
        self.engine.run(engine.FIX_MIXED if which == shortcuts.FIX_MIXED else engine.FLIP,
                        practice=self.window.isVisible() and self.window.try_has_focus())

    def _on_engine_finished(self, result: str, practice: bool) -> None:
        if result == "converted" and self.settings.play_sound:
            system.play_sound(str(DATA_DIR / "convert-sound.wav"))
        if result == "no_tools" and not practice and self.tray.isVisible():
            self.tray.showMessage("Hawwel", T("err.tools"), QSystemTrayIcon.Warning, 6000)
        self.window.on_engine_finished(result, practice)
        if result == "converted" and not practice:
            self.window.refresh_home()

    # ---------- التحويل التلقائي (بيتا) ----------

    def _start_auto(self) -> None:
        self.auto_state = auto_convert.STARTING
        self.auto.start(self.settings.turned_on_accessibility)

    def _stop_auto(self) -> None:
        self.auto_state = auto_convert.OFF
        self.auto.stop(restore=True)
        self.settings.turned_on_accessibility = False
        self.settings.save()

    def _on_auto_state(self, state: str, turned_on: bool) -> None:
        if not self.settings.auto_convert:
            return  # اتقفل قبل ما الخبر يوصل
        self.auto_state = state
        if turned_on:
            self.settings.turned_on_accessibility = True
            self.settings.save()
        self.window.refresh_settings()

    def _on_auto_converted(self, change, app) -> None:
        if self.settings.play_sound:
            system.play_sound(str(DATA_DIR / "convert-sound.wav"))
        if app.pid == os.getpid():
            return  # "جرّب هنا" ما بيتحسبش في الإحصائيات
        self.stats.record(len(" ".join(change.old)), change.to_arabic, system.display_name(app.names[0]))
        if self.window.isVisible():
            self.window.refresh_home()

    # ---------- النافذة والـ tray ----------

    def show_window(self) -> None:
        self.window.refresh_all()
        self.window.show()
        self.window.raise_()
        self.window.activateWindow()

    def tray_available(self) -> bool:
        return QSystemTrayIcon.isSystemTrayAvailable()

    def _build_tray(self) -> None:
        self.tray = QSystemTrayIcon(QIcon(str(DATA_DIR / "tray.png")), self)
        self.tray.activated.connect(
            lambda reason: reason == QSystemTrayIcon.Trigger and self.show_window())
        self._build_tray_menu()
        self.tray.setVisible(self.settings.show_tray and self.tray_available())

    def _build_tray_menu(self) -> None:
        menu = QMenu()
        menu.setLayoutDirection(Qt.RightToLeft if i18n.is_arabic() else Qt.LeftToRight)
        menu.addAction(T("menu.convert"), lambda: QTimer.singleShot(350, lambda: self.run_shortcut(shortcuts.FLIP)))
        menu.addAction(T("menu.open"), self.show_window)
        menu.addAction(T("menu.update"), lambda: (self.show_window(), self.check_updates(user=True)))
        menu.addSeparator()
        menu.addAction(T("menu.quit"), self.quit)
        self._menu = menu  # لازم نفضل ماسكينه
        self.tray.setContextMenu(menu)
        self.tray.setToolTip(T("tray.tooltip"))

    # ---------- الإعدادات (من البانل) ----------

    def shortcut(self, which: str) -> str:
        return self.settings.shortcut if which == shortcuts.FLIP else self.settings.fix_shortcut

    def shortcut_ok(self) -> bool:
        return not system.missing_tools() and system.ydotoold_running() and self.is_applied(shortcuts.FLIP)

    def is_applied(self, which: str) -> bool:
        """الاختصار متظبط في الديسكتوب؟ (True لو ميزته مقفولة، أو لو المستخدم هو اللي بيظبطه بنفسه)"""
        if which == shortcuts.FIX_MIXED and not self.settings.fix_mixed:
            return True
        return not system.is_gnome_like() or shortcuts.gnome_is_applied(which, self.shortcut(which))

    def _apply_shortcut(self, which: str) -> None:
        if which == shortcuts.FLIP:
            shortcuts.apply_gnome(which, self.settings.shortcut)
        elif self.settings.fix_mixed and not shortcuts.conflicts(self.settings.fix_shortcut, self.settings.shortcut):
            shortcuts.apply_gnome(which, self.settings.fix_shortcut)
        else:
            shortcuts.remove_gnome(which)

    def _apply_missing(self) -> bool:
        """بيظبط الاختصارات اللي لسه مش متظبطة في الديسكتوب. False لو كله كان تمام."""
        missing = [w for w in (shortcuts.FLIP, shortcuts.FIX_MIXED) if not self.is_applied(w)]
        for which in missing:
            self._apply_shortcut(which)
        return bool(missing)

    def set_shortcut(self, which: str, accel: str) -> None:
        if which == shortcuts.FLIP:
            self.settings.shortcut = accel
        else:
            self.settings.fix_shortcut = accel
        self.settings.save()
        self._apply_missing()  # الاتنين: ممكن التاني كان متعارض مع ده قبل ما يتغيّر
        self.window.refresh_all()

    def reset_shortcuts(self) -> None:
        d = Settings()
        self.settings.shortcut, self.settings.fix_shortcut = d.shortcut, d.fix_shortcut
        self.settings.save()
        self._apply_shortcut(shortcuts.FLIP)
        self._apply_shortcut(shortcuts.FIX_MIXED)
        self.window.refresh_all()

    def set_language(self, lang: str) -> None:
        self.settings.language = lang
        self.settings.save()
        i18n.set_language(lang)
        self.window.build()
        self.window.apply_colors()
        self._build_tray_menu()

    def set_theme(self, mode: str) -> None:
        self.settings.theme = mode
        self.settings.save()
        self.apply_theme()

    def apply_theme(self) -> None:
        mode = self.settings.theme
        dark = mode == "dark"
        if mode == "system":
            hints = QGuiApplication.styleHints()
            dark = hasattr(hints, "colorScheme") and hints.colorScheme() == Qt.ColorScheme.Dark
        colors = theme.colors(dark)
        ui.C.clear()
        ui.C.update(colors)
        self.qapp.setStyleSheet(theme.stylesheet(colors))
        if self.window is not None:
            self.window.apply_colors()

    def set_login(self, on: bool) -> None:
        set_launch_at_login(on, shortcuts.app_command())

    def set_tray(self, on: bool) -> None:
        self.settings.show_tray = on
        self.settings.save()
        self.tray.setVisible(on and self.tray_available())

    def set_sound(self, on: bool) -> None:
        self.settings.play_sound = on
        self.settings.save()
        if on:  # تسمعه أول ما تفعّله
            system.play_sound(str(DATA_DIR / "convert-sound.wav"))

    def set_last_word(self, on: bool) -> None:
        self.settings.convert_last_word = on
        self.settings.save()

    def set_fix_mixed(self, on: bool) -> None:
        self.settings.fix_mixed = on
        self.settings.save()
        self._apply_shortcut(shortcuts.FIX_MIXED)
        self.window.refresh_all()

    def set_auto_convert(self, on: bool) -> None:
        self.settings.auto_convert = on
        self.settings.save()
        self._start_auto() if on else self._stop_auto()
        self.window.refresh_settings()

    def set_auto_check(self, on: bool) -> None:
        self.settings.auto_check_updates = on
        self.settings.save()

    def reset_all(self) -> None:
        self.settings.reset_to_defaults()
        self._apply_shortcut(shortcuts.FLIP)
        self._apply_shortcut(shortcuts.FIX_MIXED)
        self._stop_auto()
        self.tray.setVisible(self.settings.show_tray and self.tray_available())
        self.apply_theme()
        self.window.build()
        self.window.apply_colors()

    # ---------- التحديثات ----------

    def check_updates(self, user: bool = False, done=None) -> None:
        self._update_cb = done

        def work():
            try:
                res = updater.check()
                self._update_done.emit("found" if res else "none", (res, user))
            except Exception:  # noqa: BLE001 — مفيش نت أو GitHub مش متاح: ما نزعجش المستخدم
                self._update_done.emit("failed", (None, user))

        threading.Thread(target=work, daemon=True).start()

    def _on_update_done(self, result: str, payload) -> None:
        res, user = payload
        if result != "failed":
            self.settings.last_update_check = time.time()
            self.pending_update = res
            # إشعار مرة واحدة بس لكل إصدار
            if res and not user and self.settings.last_notified_update != res[0] and self.tray.isVisible():
                self.settings.last_notified_update = res[0]
                self.tray.showMessage("Hawwel", T("tray.balloon", res[0]), QSystemTrayIcon.Information, 10000)
            self.settings.save()
        self.window.refresh_home()
        self.window.refresh_settings()
        if self._update_cb:
            cb, self._update_cb = self._update_cb, None
            cb(result)

    def quit(self) -> None:
        self.quitting = True
        self.auto.stop()
        self.tray.hide()
        self.server.close()
        QLocalServer.removeServer(socket_path())
        self.qapp.quit()
