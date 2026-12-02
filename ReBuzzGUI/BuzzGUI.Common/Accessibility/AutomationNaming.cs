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

        /// <summary>
        /// A scroll bar's arrow and page buttons have no text, so screen readers list them as nameless buttons, also
        /// while the scroll bar is hidden. Names them after their command ("Scroll up", "Page down") under
        /// <paramref name="root"/>, hidden parts included.
        /// </summary>
        public static void NameScrollBarButtons(DependencyObject root)
        {
            if (root == null) return;
            if (root is RepeatButton b && b.TemplatedParent is ScrollBar && string.IsNullOrEmpty(AutomationProperties.GetName(b)))
            {
                string? name = ScrollBarButtonName(b.Command);
                if (name != null) AutomationProperties.SetName(b, name);
            }
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
                NameScrollBarButtons(VisualTreeHelper.GetChild(root, i));
        }

        static string? ScrollBarButtonName(System.Windows.Input.ICommand? command)
        {
            if (command == ScrollBar.LineUpCommand) return "Scroll up";
            if (command == ScrollBar.LineDownCommand) return "Scroll down";
            if (command == ScrollBar.LineLeftCommand) return "Scroll left";
            if (command == ScrollBar.LineRightCommand) return "Scroll right";
            if (command == ScrollBar.PageUpCommand) return "Page up";
            if (command == ScrollBar.PageDownCommand) return "Page down";
            if (command == ScrollBar.PageLeftCommand) return "Page left";
            if (command == ScrollBar.PageRightCommand) return "Page right";
            return null;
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

            // Explicit labels first: <Label Target="x">Pattern:</Label> shows on screen but WPF
            // does not give it to screen readers.
            LinkLabels(root);
            Walk(root);
            NameScrollBarButtons(root);
        }

        static void LinkLabels(DependencyObject node)
        {
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is Label label && label.Target is FrameworkElement target &&
                    string.IsNullOrWhiteSpace(AutomationProperties.GetName(target)))
                {
                    var text = CleanLabel(TextOf(label.Content));
                    if (!string.IsNullOrWhiteSpace(text))
                        AutomationProperties.SetName(target, text);
                }
                LinkLabels(child);
            }
        }

        /// <summary>"_Pattern:" -> "Pattern", ":Midi Edit" -> "Midi Edit".</summary>
        static string CleanLabel(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            var t = Regex.Replace(text, "_(?!_)", "").Replace("__", "_");
            return t.Trim().Trim(':').Trim();
        }

        /// <summary>Text of simple content: a string, or a Label / TextBlock / AccessText holding one.</summary>
        static string? TextOf(object? content) => content switch
        {
            string s => s,
            TextBlock tb => tb.Text,
            AccessText at => at.Text,
            Label l => TextOf(l.Content),
            _ => null
        };

        static void Walk(DependencyObject node)
        {
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is FrameworkElement fe && NeedsName(fe))
                    NameElement(fe);

                // A toolbar's overflow button (part of its template) appears when items don't fit.
                if (child is ToolBar tb && tb.Template?.FindName("OverflowButton", tb) is ButtonBase overflow &&
                    string.IsNullOrWhiteSpace(AutomationProperties.GetName(overflow)))
                {
                    AutomationProperties.SetName(overflow, "More toolbar items");
                }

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

            // Buttons with text content are already named by their text, except tiny symbol
            // buttons ("+", "C", "X") that explain themselves only in a tooltip.
            if (fe is ContentControl cc && cc.Content is string s && !string.IsNullOrWhiteSpace(s))
                return s.Trim().Length <= 3 && fe.ToolTip != null;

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

            // A checkbox whose content is a Label or TextBlock ("Midi Edit").
            if (fe is ContentControl content && !(content.Content is string))
            {
                var inner = CleanLabel(TextOf(content.Content));
                if (!string.IsNullOrWhiteSpace(inner))
                {
                    AutomationProperties.SetName(fe, inner);
                    return;
                }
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
                Label l => TextOf(l.Content),
                ContentControl c => c.Content as string,
                _ => null
            };

            return string.IsNullOrWhiteSpace(text) ? null : CleanLabel(text);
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
