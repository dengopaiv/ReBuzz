using ReBuzz.Diagnostics;
using System;
using System.Windows;
using System.Windows.Threading;

namespace ReBuzz
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        public App()
        {
            SessionLog.Start(SessionLog.DefaultFolder, $"ReBuzz built {ReBuzz.Properties.Resources.BuildDate.Trim()}, {AppContext.BaseDirectory}");
            CrashLog.ExcludeFromErrorReporting();
            AppDomain.CurrentDomain.ProcessExit += (s, e) => SessionLog.Stop();
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => SessionLog.Error("Unobserved task exception: " + e.Exception);

            Dispatcher.CurrentDispatcher.UnhandledException += ExHandler;
            AppDomain.CurrentDomain.UnhandledException += ADExHandler;
            base.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            StartFocusLog();
        }

        /// <summary>
        /// Developer aid for the accessibility audit: set REBUZZ_FOCUS_LOG=&lt;file&gt; to get every keyboard focus
        /// change written there (element type, x:Name, spoken name, parents), including elements a screen reader
        /// cannot see.
        /// </summary>
        static void StartFocusLog()
        {
            var path = Environment.GetEnvironmentVariable("REBUZZ_FOCUS_LOG");
            if (string.IsNullOrEmpty(path)) return;
            EventManager.RegisterClassHandler(typeof(UIElement), System.Windows.Input.Keyboard.GotKeyboardFocusEvent,
                new System.Windows.Input.KeyboardFocusChangedEventHandler((s, e) =>
                {
                    if (!ReferenceEquals(s, e.NewFocus)) return;
                    try
                    {
                        string Describe(object o) => o is FrameworkElement f
                            ? f.GetType().Name + (string.IsNullOrEmpty(f.Name) ? "" : "#" + f.Name)
                            : o?.GetType().Name ?? "null";
                        var el = e.NewFocus as DependencyObject;
                        var peer = el is UIElement ue ? System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(ue) ?? System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(ue) : null;
                        var chain = new System.Collections.Generic.List<string>();
                        for (var p = el != null ? System.Windows.Media.VisualTreeHelper.GetParent(el) : null; p != null && chain.Count < 6; p = System.Windows.Media.VisualTreeHelper.GetParent(p))
                            chain.Add(Describe(p));
                        System.IO.File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff}	{Describe(e.NewFocus)}	peer={(peer == null ? "none" : peer.GetAutomationControlType() + " '" + peer.GetName() + "'")}	mods={System.Windows.Input.Keyboard.Modifiers}	in {string.Join(" < ", chain)}{Environment.NewLine}");
                    }
                    catch { }
                }), true);
        }

        public static void ExHandler(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            CrashLog.ReBuzzFailed(e.Exception, "Unhandled exception in the user interface");
            ExitOrIgnoreDependingOnUserChoice(e.Exception);
            e.Handled = true;
        }

        public static void ADExHandler(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception ex)
            {
                CrashLog.ReBuzzFailed(ex, e.IsTerminating ? "Unhandled exception that ends ReBuzz" : "Unhandled exception");
                ExitOrIgnoreDependingOnUserChoice(ex);
            }
        }

        private static void ExitOrIgnoreDependingOnUserChoice(Exception ex)
        {
            var result = MessageBox.Show(
                GetFullExceptionMessage(ex)
                + "Do you want the application to terminate? " +
                "Not terminating the application might leave an unresponsive process running in the background.",
                "Unhandled Exception — " + (ex.Source ?? "ReBuzz"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Error,
                MessageBoxResult.No);

            if (result == MessageBoxResult.Yes)
            {
                Environment.Exit(1);
            }
        }

        private static string GetFullExceptionMessage(Exception ex)
        {
            var message = "";
            while (ex != null)
            {
                message += ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace + "\n\n";
                ex = ex.InnerException;
            }
            return message;
        }
    }
}
