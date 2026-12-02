using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// Shift+F10 is the keyboard's context menu key. Where nothing has a menu, Windows treats the F10 as "open the
    /// window's system menu" (Restore, Move, Minimize...), which is confusing there. This stops that in every ReBuzz
    /// window and says "No menu here" instead. F10, Alt and Alt+Space still open the menu bar and the system menu.
    /// </summary>
    public static class SystemMenuGuard
    {
        static bool registered;
        static readonly ConditionalWeakTable<HwndSource, object> hooked = new();
        static bool shiftF10;

        /// <summary>Call once: windows are hooked as the keyboard first comes into them.</summary>
        public static void Register()
        {
            if (registered) return;
            registered = true;
            EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent,
                new KeyboardFocusChangedEventHandler((s, e) => Hook(e.NewFocus as DependencyObject)), true);
        }

        static void Hook(DependencyObject? element)
        {
            if (element is not Visual visual || PresentationSource.FromVisual(visual) is not HwndSource source) return;
            if (hooked.TryGetValue(source, out _)) return;
            hooked.Add(source, new object());
            source.AddHook(WndProc);
        }

        const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_SYSCOMMAND = 0x112, SC_KEYMENU = 0xF100, VK_F10 = 0x79;

        static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SYSKEYDOWN || msg == WM_KEYDOWN)
            {
                shiftF10 = (int)wParam == VK_F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            }
            else if (msg == WM_SYSCOMMAND && ((int)wParam & 0xFFF0) == SC_KEYMENU && lParam == IntPtr.Zero && shiftF10)
            {
                // The F10 key-up reached Windows unhandled: no context menu took it.
                shiftF10 = false;
                handled = true;
                ScreenReader.Announce("No menu here");
            }
            return IntPtr.Zero;
        }
    }
}
