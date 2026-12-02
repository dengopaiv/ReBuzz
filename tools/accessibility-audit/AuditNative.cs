// Win32 helpers for the machine accessibility audit (loaded by Add-Type in Windows PowerShell: C# 5 only).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class AuditNative
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO { public int cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rc; }

    delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] s);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] s);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint tid, ref GUITHREADINFO g);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint tid, EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder b, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder b, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);

    
    static uint ThreadOf(IntPtr h) { uint pid; return GetWindowThreadProcessId(h, out pid); }

    public static string ClassOf(IntPtr h) { var b = new StringBuilder(256); GetClassName(h, b, 256); return b.ToString(); }
    public static string TextOf(IntPtr h) { var b = new StringBuilder(4096); GetWindowText(h, b, 4096); return b.ToString(); }

    /// <summary>False when the window's thread doesn't answer within the timeout (hung).</summary>
    public static bool Responding(IntPtr h, int timeoutMs)
    {
        IntPtr r;
        return SendMessageTimeout(h, 0 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero, 2 /*SMTO_ABORTIFHUNG*/, (uint)timeoutMs, out r) != IntPtr.Zero;
    }

    /// <summary>Visible top-level windows of the UI thread that owns <paramref name="main"/>.</summary>
    public static IntPtr[] ThreadWindows(IntPtr main)
    {
        var list = new List<IntPtr>();
        EnumThreadWindows(ThreadOf(main), delegate (IntPtr h, IntPtr l) { if (IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
        return list.ToArray();
    }

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);

    /// <summary>Visible top-level windows of any thread of the process that owns <paramref name="main"/>.</summary>
    public static IntPtr[] ProcessWindows(IntPtr main)
    {
        uint pid; GetWindowThreadProcessId(main, out pid);
        var list = new List<IntPtr>();
        EnumWindows(delegate (IntPtr h, IntPtr l) { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
        return list.ToArray();
    }

    /// <summary>The window that has the keyboard on the UI thread (what a real key press would reach).</summary>
    public static IntPtr FocusWindow(IntPtr main)
    {
        var g = new GUITHREADINFO(); g.cbSize = Marshal.SizeOf(g);
        if (!GetGUIThreadInfo(ThreadOf(main), ref g)) return main;
        if (g.hwndFocus != IntPtr.Zero) return g.hwndFocus;
        return g.hwndActive != IntPtr.Zero ? g.hwndActive : main;
    }

    /// <summary>Texts of a dialog's child windows (message, buttons).</summary>
    public static string ChildTexts(IntPtr dialog)
    {
        var sb = new StringBuilder();
        EnumChildWindows(dialog, delegate (IntPtr h, IntPtr l) { string t = TextOf(h); if (t.Length > 0) sb.Append(t).Append(" | "); return true; }, IntPtr.Zero);
        return sb.ToString();
    }

    /// <summary>Clicks the first child button whose text is one of <paramref name="texts"/>; false if none.</summary>
    public static bool ClickButton(IntPtr dialog, string[] texts)
    {
        IntPtr hit = IntPtr.Zero;
        foreach (string want in texts)
        {
            EnumChildWindows(dialog, delegate (IntPtr h, IntPtr l)
            {
                if (hit == IntPtr.Zero && ClassOf(h) == "Button" && string.Equals(TextOf(h).Replace("&", ""), want, StringComparison.OrdinalIgnoreCase)) hit = h;
                return true;
            }, IntPtr.Zero);
            if (hit != IntPtr.Zero) break;
        }
        if (hit == IntPtr.Zero) return false;
        PostMessage(hit, 0x00F5 /*BM_CLICK*/, IntPtr.Zero, IntPtr.Zero);
        return true;
    }

    public static void Close(IntPtr h) { PostMessage(h, 0x0010 /*WM_CLOSE*/, IntPtr.Zero, IntPtr.Zero); }

    static void SetMods(bool ctrl, bool shift)
    {
        var s = new byte[256];
        GetKeyboardState(s);
        // Every modifier, left and right: a stale Shift or Alt in the shared state turned Tab into Shift+Tab.
        foreach (int vk in new[] { 0x10, 0xA0, 0xA1 }) s[vk] = (byte)(shift ? 0x80 : 0);          // Shift, LShift, RShift
        foreach (int vk in new[] { 0x11, 0xA2, 0xA3 }) s[vk] = (byte)(ctrl ? 0x80 : 0);           // Ctrl, LCtrl, RCtrl
        foreach (int vk in new[] { 0x12, 0xA4, 0xA5, 0x5B, 0x5C }) s[vk] = 0;                      // Alt, LAlt, RAlt, LWin, RWin
        SetKeyboardState(s);
    }

    /// <summary>
    /// Posts a key press to <paramref name="hwnd"/>. With modifiers the caller's input is attached to the target
    /// thread and the shared keyboard state says Ctrl / Shift are down while the key is handled.
    /// </summary>
    public static void Press(IntPtr hwnd, int vk, bool ctrl, bool shift, int holdMs)
    {
        uint target = ThreadOf(hwnd), me = GetCurrentThreadId();
        bool attached = AttachThreadInput(me, target, true);
        try
        {
            SetMods(ctrl, shift);
            // F10 and Alt arrive as system keys (WM_SYSKEYDOWN / WM_SYSKEYUP), as from a real keyboard: an unhandled
            // F10 key-up opens the window's system menu.
            bool sys = vk == 0x79 || vk == 0x12;
            PostMessage(hwnd, sys ? 0x104u : 0x100u, (IntPtr)vk, (IntPtr)1);
            PostMessage(hwnd, sys ? 0x105u : 0x101u, (IntPtr)vk, unchecked((IntPtr)(int)0xC0000001));
            Thread.Sleep(Math.Max(holdMs, 60));
        }
        finally
        {
            SetMods(false, false);
            if (attached) AttachThreadInput(me, target, false);
        }
    }
}
