using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// Gives screen reader names to controls that only have an icon.
    ///
    /// ReBuzz themes are loose XAML files (RunTime\Themes\...), and their toolbar buttons are
    /// images with a tooltip. A screen reader would announce them as just "button". This walks
    /// a loaded element tree and names every unnamed interactive control from, in order:
    ///   1. its tooltip text ("Play (F5)" becomes name "Play", accelerator "F5")
    ///   2. the label just before it in the same panel ("TPB:" becomes "TPB")
    ///   3. the property its value is bound to ("MasterVolume" becomes "Master volume")
    /// Controls that already have a name, or that are parts of another control's template,
    /// are left alone. Safe to call repeatedly (e.g. after a theme change).
    /// </summary>
    public static class AutomationNaming
    {
        static readonly Regex ShortcutInParens = new Regex(@"^(?<name>.*?)\s*\((?<key>[^()]*)\)\s*$");

        static bool menuShortcutsRegistered;

        /// <summary>
        /// WPF shows a menu item's InputGestureText ("Ctrl+N") on screen but does not expose it to
        /// UI Automation, so screen readers never announce menu shortcuts. This copies it into
        /// AutomationProperties.AcceleratorKey for every MenuItem in the application. Call once.
        /// </summary>
        public static void ExposeMenuShortcuts()
        {
            if (menuShortcutsRegistered)
                return;
            menuShortcutsRegistered = true;

            // When a context menu or a submenu opens, its item containers exist (or are about to):
            // copy the shown shortcut of each item into the automation property.
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
                new RoutedEventHandler((sender, e) => CopyShortcutsLater(sender as ItemsControl)));
            EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent,
                new RoutedEventHandler((sender, e) => CopyShortcutsLater(sender as ItemsControl)));
        }

        static void CopyShortcutsLater(ItemsControl? menu)
        {
            if (menu == null)
                return;
            CopyShortcuts(menu);
            // Containers of a just-opened popup can be generated a moment later.
            menu.Dispatcher.BeginInvoke(new System.Action(() => CopyShortcuts(menu)), System.Windows.Threading.DispatcherPriority.Loaded);
            menu.Dispatcher.BeginInvoke(new System.Action(() => CopyShortcuts(menu)), System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        static void CopyShortcuts(ItemsControl menu)
        {
            for (int i = 0; i < menu.Items.Count; i++)
            {
                var mi = menu.Items[i] as MenuItem ?? menu.ItemContainerGenerator.ContainerFromIndex(i) as MenuItem;
                if (mi != null && !string.IsNullOrWhiteSpace(mi.InputGestureText) &&
                    string.IsNullOrEmpty(AutomationProperties.GetAcceleratorKey(mi)))
                {
                    AutomationProperties.SetAcceleratorKey(mi, mi.InputGestureText);
                }
            }
        }

        public static void NameUnlabeledControls(DependencyObject root)
        {
            if (root == null)
                return;

            Walk(root);
        }

        static void Walk(DependencyObject node)
        {
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is FrameworkElement fe && NeedsName(fe))
                    NameElement(fe);
                Walk(child);
            }
        }

        static bool NeedsName(FrameworkElement fe)
        {
            if (fe.TemplatedParent != null)
                return false;   // part of a control template (scrollbar buttons, thumbs...)

            if (!(fe is ButtonBase || fe is RangeBase || fe is ComboBox || fe is TextBox || fe is NumericUpDown))
                return false;

            if (!string.IsNullOrWhiteSpace(AutomationProperties.GetName(fe)))
                return false;

            // Buttons with text content are already named by their text.
            if (fe is ContentControl cc && cc.Content is string s && !string.IsNullOrWhiteSpace(s))
                return false;

            return true;
        }

        static void NameElement(FrameworkElement fe)
        {
            var tip = fe.ToolTip as string ?? (fe.ToolTip as ToolTip)?.Content as string;
            if (!string.IsNullOrWhiteSpace(tip))
            {
                var m = ShortcutInParens.Match(tip.Trim());
                if (m.Success && m.Groups["name"].Value.Length > 0)
                {
                    AutomationProperties.SetName(fe, m.Groups["name"].Value);
                    if (string.IsNullOrEmpty(AutomationProperties.GetAcceleratorKey(fe)))
                        AutomationProperties.SetAcceleratorKey(fe, m.Groups["key"].Value);
                }
                else
                {
                    AutomationProperties.SetName(fe, tip.Trim());
                }
                return;
            }

            var label = PrecedingLabel(fe);
            if (!string.IsNullOrWhiteSpace(label))
            {
                AutomationProperties.SetName(fe, label);
                return;
            }

            var bound = BoundPropertyName(fe);
            if (!string.IsNullOrWhiteSpace(bound))
                AutomationProperties.SetName(fe, bound);
        }

        static string? PrecedingLabel(FrameworkElement fe)
        {
            if (VisualTreeHelper.GetParent(fe) is not Panel panel)
                return null;

            int index = panel.Children.IndexOf(fe);
            if (index <= 0)
                return null;

            string? text = panel.Children[index - 1] switch
            {
                TextBlock tb => tb.Text,
                Label l => l.Content as string,
                ContentControl c => c.Content as string,
                _ => null
            };

            return text?.Trim().TrimEnd(':').Trim();
        }

        static string? BoundPropertyName(FrameworkElement fe)
        {
            DependencyProperty? dp = fe switch
            {
                RangeBase => RangeBase.ValueProperty,
                ToggleButton => ToggleButton.IsCheckedProperty,
                ComboBox => Selector.SelectedItemProperty,
                TextBox => TextBox.TextProperty,
                NumericUpDown => NumericUpDown.ValueProperty,
                _ => null
            };
            if (dp == null)
                return null;

            var path = BindingOperations.GetBinding(fe, dp)?.Path?.Path;
            if (string.IsNullOrEmpty(path))
                return null;

            var last = path.Split('.').Last();
            // "MasterVolume" -> "Master volume"
            var words = Regex.Replace(last, "(?<=[a-z0-9])(?=[A-Z])", " ");
            return words.Length > 1 ? char.ToUpper(words[0]) + words.Substring(1).ToLower() : words;
        }
    }
}
