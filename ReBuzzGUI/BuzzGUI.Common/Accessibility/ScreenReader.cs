using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// Speaks short messages through whatever screen reader is running (NVDA, JAWS, Narrator...).
    ///
    /// Uses UI Automation notification events (UiaRaiseNotificationEvent), which every modern
    /// Windows screen reader supports. No screen reader specific DLLs are needed, and when no
    /// screen reader is listening the call costs next to nothing.
    /// </summary>
    public static class ScreenReader
    {
        const string ActivityId = "ReBuzz";

        /// <summary>Master switch for spoken announcements.</summary>
        public static bool AnnouncementsEnabled { get; set; } = true;

        /// <summary>The last text that was announced. Useful for "repeat last message" and for tests.</summary>
        public static string LastAnnouncement { get; private set; } = string.Empty;

        /// <summary>Raised for every announcement (after filtering). Lets hosts log or display them.</summary>
        public static event Action<string>? Announced;

        /// <summary>
        /// Announce text to the screen reader.
        /// </summary>
        /// <param name="text">What to say.</param>
        /// <param name="interrupt">
        /// true: replaces anything still queued from ReBuzz (good for cursor movement, where only the
        /// latest position matters). false: queued after previous announcements.
        /// </param>
        public static void Announce(string? text, bool interrupt = true)
        {
            if (!AnnouncementsEnabled || string.IsNullOrWhiteSpace(text))
                return;

            var app = Application.Current;
            if (app == null)
                return;

            if (!app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(new Action(() => Announce(text, interrupt)));
                return;
            }

            LastAnnouncement = text;
            Announced?.Invoke(text);
            LogToFile(text);

            try
            {
                var source = FindSourceElement(app);
                if (source == null)
                    return;

                var peer = UIElementAutomationPeer.FromElement(source) ?? UIElementAutomationPeer.CreatePeerForElement(source);
                peer?.RaiseNotificationEvent(
                    AutomationNotificationKind.Other,
                    interrupt ? AutomationNotificationProcessing.ImportantMostRecent : AutomationNotificationProcessing.ImportantAll,
                    text,
                    ActivityId);
            }
            catch (Exception)
            {
                // Accessibility must never take the application down.
            }
        }

        /// <summary>Repeats the last announcement.</summary>
        public static void RepeatLast()
        {
            var last = LastAnnouncement;
            if (!string.IsNullOrEmpty(last))
                Announce(last);
        }

        /// <summary>
        /// True when Windows reports that a screen reader is running (SPI_GETSCREENREADER).
        /// NVDA, JAWS and Narrator all set this flag.
        /// </summary>
        public static bool IsScreenReaderRunning
        {
            get
            {
                try
                {
                    bool running = false;
                    return SystemParametersInfo(SPI_GETSCREENREADER, 0, ref running, 0) && running;
                }
                catch
                {
                    return false;
                }
            }
        }

        static UIElement? FindSourceElement(Application app)
        {
            // Notifications are most reliably spoken when raised from the focused element
            // (NVDA ignores events from windows that are not in the foreground).
            if (Keyboard.FocusedElement is UIElement focused && PresentationSourceAlive(focused))
                return focused;

            foreach (Window w in app.Windows)
            {
                if (w.IsActive)
                    return w;
            }

            return app.MainWindow;
        }

        static bool PresentationSourceAlive(UIElement e) => PresentationSource.FromVisual(e) != null;

        // Developer aid: set REBUZZ_SPEECH_LOG=<file> to get every announcement written to a file.
        // Lets you check what a screen reader user hears without running one.
        static readonly string? speechLogPath = Environment.GetEnvironmentVariable("REBUZZ_SPEECH_LOG");

        static void LogToFile(string text)
        {
            if (string.IsNullOrEmpty(speechLogPath))
                return;
            try
            {
                System.IO.File.AppendAllText(speechLogPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + text + Environment.NewLine);
            }
            catch
            {
            }
        }

        const uint SPI_GETSCREENREADER = 0x0046;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SystemParametersInfo(uint uiAction, uint uiParam, [MarshalAs(UnmanagedType.Bool)] ref bool pvParam, uint fWinIni);
    }
}
