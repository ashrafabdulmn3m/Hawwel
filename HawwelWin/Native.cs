using System.Runtime.InteropServices;

namespace Hawwel;

/// <summary>استدعاءات Win32 اللي محتاجينها.</summary>
internal static class Native
{
    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_WIN = 0x0008, MOD_NOREPEAT = 0x4000;

    public const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    public const ushort VK_C = 0x43, VK_V = 0x56, VK_LEFT = 0x25, VK_RIGHT = 0x27, VK_HOME = 0x24, VK_RETURN = 0x0D;
    public const ushort VK_BACK = 0x08, VK_TAB = 0x09, VK_SPACE = 0x20, VK_CAPITAL = 0x14;

    /// <summary>علامة على الضغطات اللي حوّل بيبعتها، علشان متابعة الكتابة ما تعدّهاش كأن المستخدم كتبها</summary>
    public static readonly IntPtr Tag = new(0x48575731); // "HWW1"

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001, KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_UNICODE = 0x0004;
    public const uint KLF_NOACTIVATE = 0x0001;
    private const uint MAPVK_VSC_TO_VK_EX = 3;

    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    public const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;

    /// <summary>بيغيّر لغة الكيبورد للبرنامج اللي قدام (أو للنافذة دي بالذات)</summary>
    public static void SwitchLayout(IntPtr hkl, IntPtr window = default)
    {
        if (hkl == IntPtr.Zero) return;
        var hwnd = window != IntPtr.Zero ? window : GetForegroundWindow();
        if (hwnd != IntPtr.Zero) PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
    }
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadKeyboardLayout(string klid, uint flags);
    [DllImport("user32.dll")] public static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr hkl);
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[]? lpList);
    [DllImport("user32.dll")]
    public static extern int ToUnicodeEx(uint vk, uint scanCode, byte[] keyState,
        [Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder buf,
        int bufSize, uint flags, IntPtr hkl);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint n, INPUT[] inputs, int size);

    /// <summary>الكيبوردات المثبّتة عند المستخدم حالياً (اللي في شريط اللغة).</summary>
    public static IntPtr[] InstalledLayouts()
    {
        int n = GetKeyboardLayoutList(0, null);
        if (n <= 0) return Array.Empty<IntPtr>();
        var list = new IntPtr[n];
        n = GetKeyboardLayoutList(n, list);
        return list.Take(Math.Max(n, 0)).ToArray();
    }

    public static uint VkFromScan(uint scan, IntPtr hkl) => MapVirtualKeyEx(scan, MAPVK_VSC_TO_VK_EX, hkl);

    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static string? ForegroundProcessName()
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return null; }
    }

    // ---- SendInput ----

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;   // يضمن الحجم الصحيح للـ union على x86 و x64
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

    private static INPUT Key(ushort vk, ushort scan, uint flags) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Tag } }
    };

    private static void Send(List<INPUT> list) =>
        SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<INPUT>());

    private static uint Ext(ushort vk) => vk is VK_LEFT or VK_RIGHT or VK_HOME ? KEYEVENTF_EXTENDEDKEY : 0;

    /// <summary>يضغط مفتاح مع مفاتيح تعديل (Ctrl/Shift/Alt) كلها في دفعة واحدة.</summary>
    public static void Press(ushort key, params ushort[] modifiers)
    {
        var list = new List<INPUT>();
        foreach (var m in modifiers) list.Add(Key(m, 0, 0));
        list.Add(Key(key, 0, Ext(key)));
        list.Add(Key(key, 0, Ext(key) | KEYEVENTF_KEYUP));
        foreach (var m in modifiers.Reverse()) list.Add(Key(m, 0, KEYEVENTF_KEYUP));
        Send(list);
    }

    /// <summary>يكتب النص حرف حرف (Unicode) بدل اللصق — للبرامج اللي مش بتحب Ctrl+V.</summary>
    public static void TypeText(string text)
    {
        var list = new List<INPUT>();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') continue; }
            if (c == '\r' || c == '\n')
            {
                list.Add(Key(VK_RETURN, 0, 0));
                list.Add(Key(VK_RETURN, 0, KEYEVENTF_KEYUP));
                continue;
            }
            list.Add(Key(0, c, KEYEVENTF_UNICODE));
            list.Add(Key(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
        }
        // على دفعات صغيرة زي نسخة الماك (20 حرف)
        for (int i = 0; i < list.Count; i += 40)
            Send(list.GetRange(i, Math.Min(40, list.Count - i)));
    }

    /// <summary>
    /// التحويل وانت بتكتب: بيمسح آخر كام حرف، وبيكتب الكلام الجديد، وبعدين يضغط الزرار اللي خلّص الكلمة
    /// (مسافة/Enter/Tab). كله دفعة واحدة، فمفيش حرف من اللي المستخدم بيكتبه بيدخل في النص.
    /// الزرار بينزل بس: الرفع بييجي من إيد المستخدم.
    /// </summary>
    public static bool ReplaceTyped(int backspaces, string text, ushort key, ushort scan, bool extended)
    {
        var list = new List<INPUT>(2 * (backspaces + text.Length) + 1);
        ushort backScan = (ushort)MapVirtualKeyEx(VK_BACK, 0, IntPtr.Zero); // بعض البرامج بتقرا الـ scan code
        for (int i = 0; i < backspaces; i++)
        {
            list.Add(Key(VK_BACK, backScan, 0));
            list.Add(Key(VK_BACK, backScan, KEYEVENTF_KEYUP));
        }
        foreach (char c in text)
        {
            list.Add(Key(0, c, KEYEVENTF_UNICODE));
            list.Add(Key(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
        }
        list.Add(Key(key, scan, extended ? KEYEVENTF_EXTENDEDKEY : 0));
        return SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<INPUT>()) == list.Count;
    }

    public static bool CapsLockOn => (GetKeyState(VK_CAPITAL) & 1) != 0;

    // ---- متابعة الكتابة (KeyboardListener) ----

    public const int WH_KEYBOARD_LL = 13;
    public const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, WM_INPUT = 0x00FF, WM_TIMER = 0x0113, WM_APP = 0x8000, WM_QUIT = 0x0012;

    public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
    public const uint LLKHF_EXTENDED = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")] public static extern bool PeekMessage(out MSG msg, IntPtr hWnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] public static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] public static extern bool PostThreadMessage(uint thread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] public static extern short GetKeyState(int vKey);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint threadId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateWindowEx(uint exStyle, string className, string? name, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize, flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public int left, top, right, bottom;
    }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);

    /// <summary>النافذة اللي الكيبورد بيكتب فيها (ممكن تكون خانة جوّه البرنامج اللي قدام)</summary>
    public static IntPtr FocusedWindow()
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        return GetGUIThreadInfo(0, ref info) && info.hwndFocus != IntPtr.Zero ? info.hwndFocus : GetForegroundWindow();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, [Out] char[] name, int max);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hWnd, int index);

    /// <summary>خانة ويندوز عادية: هي باسورد؟ (من غير ما نسأل البرنامج)</summary>
    public static FieldKind WindowFieldKind(IntPtr hwnd)
    {
        var name = new char[64];
        int n = GetClassName(hwnd, name, name.Length);
        return n <= 0 ? FieldKind.Unknown : FieldRules.ClassifyWindow(new string(name, 0, n), GetWindowLong(hwnd, -16));
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref uint size);

    /// <summary>
    /// اسم البرنامج صاحب النافذة (من غير .exe). أسرع بكتير من Process.GetProcessById، فينفع يتنادى من الـ hook.
    /// </summary>
    public static string? ProcessNameOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var buf = new char[1024];
            uint size = (uint)buf.Length;
            return QueryFullProcessImageName(h, 0, buf, ref size)
                ? System.IO.Path.GetFileNameWithoutExtension(new string(buf, 0, (int)size)) : null;
        }
        finally { CloseHandle(h); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    /// <summary>من كام مللي ثانية حصلت آخر حركة على الكيبورد أو الماوس</summary>
    public static uint IdleMilliseconds()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.dwTime) : uint.MaxValue;
    }

    // ---- ضغطات الماوس واللمس (Raw Input: بتوصلنا متأخر شوية بس عمرها ما بتعطّل الماوس، عكس الـ hook) ----

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE { public ushort usagePage, usage; public uint flags; public IntPtr target; }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr input, uint command, [Out] byte[] data, ref uint size, uint headerSize);

    private const uint RIDEV_REMOVE = 0x1, RIDEV_INPUTSINK = 0x100, RID_INPUT = 0x10000003;

    /// <summary>window: النافذة اللي WM_INPUT هيوصلها. Zero = وقّف.</summary>
    public static bool WatchPointers(IntPtr window)
    {
        uint flags = window == IntPtr.Zero ? RIDEV_REMOVE : RIDEV_INPUTSINK;
        RAWINPUTDEVICE Device(ushort page, ushort usage) => new() { usagePage = page, usage = usage, flags = flags, target = window };
        uint size = (uint)Marshal.SizeOf<RAWINPUTDEVICE>();
        // اللمس والقلم ممكن ما يكونوش موجودين، فبنسجّلهم لوحدهم
        RegisterRawInputDevices(new[] { Device(0x0D, 0x04), Device(0x0D, 0x02) }, 2, size);
        return RegisterRawInputDevices(new[] { Device(0x01, 0x02) }, 1, size);
    }

    /// <summary>الحدث ده ضغطة (زرار ماوس نزل، أو لمس/قلم)؟ مش مجرد حركة.</summary>
    public static bool IsPointerPress(IntPtr rawInput, byte[] buffer)
    {
        uint header = (uint)(8 + 2 * IntPtr.Size), size = (uint)buffer.Length;
        uint got = GetRawInputData(rawInput, RID_INPUT, buffer, ref size, header);
        if (got == uint.MaxValue || got < 4) return true; // لمس بيبعت بيانات أكبر من الـ buffer: نعتبره ضغطة
        if (BitConverter.ToUInt32(buffer, 0) != 0) return true; // مش ماوس
        // RAWMOUSE: usFlags (2) + حشو (2) + usButtonFlags (2)
        ushort buttons = BitConverter.ToUInt16(buffer, (int)header + 4);
        const ushort Downs = 0x0001 | 0x0004 | 0x0010 | 0x0040 | 0x0100;
        return (buttons & Downs) != 0;
    }
}
