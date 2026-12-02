using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// Gives names to controls that screen readers would announce without one, in windows whose code we don't
    /// have (machine GUIs that exist only as DLLs) or whose XAML comes from themes. Runs when the window
    /// lays out, so controls that appear later (other tabs, list items) are named too. Where a name comes from,
    /// in order:
    /// 1. the data: a parameter (<see cref="IDescribedValue"/>) or a bound object's Name property;
    /// 2. the tooltip;
    /// 3. the command of an image-only button ("UndoCommand": "Undo");
    /// 4. the text label nearest to the left on the same line, or else above it (a column heading). Labels
    ///    used for more than one control are numbered in reading order: "Channel 1", "Channel 2".
    /// List items shown as a program type name ("LoopRecorder.GUI.ConnectionVM") are named from the item's
    /// Name / Title / Text property or the text their template shows.
    /// </summary>
    public static class RuntimeLabeler
    {
        static readonly DependencyProperty AttachedProperty =
            DependencyProperty.RegisterAttached("RuntimeLabelerAttached", typeof(bool), typeof(RuntimeLabeler), new PropertyMetadata(false));

        /// <summary>Set on the names this class gave, so later passes may replace them (layout can change).</summary>
        static readonly DependencyProperty GivenNameProperty =
            DependencyProperty.RegisterAttached("RuntimeLabelerGivenName", typeof(string), typeof(RuntimeLabeler), new PropertyMetadata(null));

        /// <summary>Names the window's controls now and again whenever its layout settles.</summary>
        public static void Attach(Window window)
        {
            if (window == null || (bool)window.GetValue(AttachedProperty)) return;
            window.SetValue(AttachedProperty, true);

            var timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(600) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                try { LabelTree(window); } catch { }
            };
            EventHandler schedule = (s, e) => { if (!timer.IsEnabled && window.IsVisible) timer.Start(); };
            window.LayoutUpdated += schedule;
            window.IsVisibleChanged += (s, e) => schedule(s, EventArgs.Empty);
            window.Closed += (s, e) => { timer.Stop(); window.LayoutUpdated -= schedule; };
            schedule(window, EventArgs.Empty);
        }

        // ------------------------------------------------------------------ the pass

        public static void LabelTree(FrameworkElement root)
        {
            var texts = new List<(string text, Rect rect)>();
            var controls = new List<FrameworkElement>();
            var itemsControls = new List<ItemsControl>();
            Collect(root, root, texts, controls, itemsControls, insideControl: false);
            AutomationNaming.NameScrollBarButtons(root);

            foreach (var ic in itemsControls) NameItems(ic);

            var fromLayout = new List<(FrameworkElement control, string name, Rect rect)>();
            var unlabelled = new List<(FrameworkElement control, Rect rect, int row, int column)>();
            foreach (var c in controls)
            {
                if (!NeedsName(c)) continue;
                string name = c is TabControl ? "Pages" : c is Menu ? "Menu bar" : null;
                name = name ?? FromData(c) ?? FromToolTip(c) ?? FromCommand(c) ?? FromElementName(c);
                if (name != null) { Give(c, name); continue; }
                var rect = Bounds(c, root);
                if (rect == Rect.Empty) continue;
                unlabelled.Add((c, rect, RowLabel(rect, texts), ColumnLabel(rect, texts)));
            }

            // A table: a label at the start of each row and a heading over each column ("Play" / "Channel"). A control
            // whose row label and column heading both label other controls too is named "Play, Channel".
            var rowUse = unlabelled.Where(u => u.row >= 0).GroupBy(u => u.row).ToDictionary(g => g.Key, g => g.Count());
            var colUse = unlabelled.Where(u => u.column >= 0).GroupBy(u => u.column).ToDictionary(g => g.Key, g => g.Count());
            foreach (var u in unlabelled)
            {
                string name;
                if (u.row >= 0 && u.column >= 0 && rowUse[u.row] >= 2 && colUse[u.column] >= 2 &&
                    texts[u.column].rect.Bottom <= texts[u.row].rect.Top + 4)
                    name = texts[u.row].text == texts[u.column].text ? texts[u.row].text : $"{texts[u.row].text}, {texts[u.column].text}";
                else
                    name = FromNearbyText(u.rect, texts) ?? FromItemsSource(u.control);
                if (name != null) fromLayout.Add((u.control, name, u.rect));
            }

            // A label that names several controls is a column heading or a repeated row label: number them.
            foreach (var group in fromLayout.GroupBy(x => x.name))
            {
                var list = group.OrderBy(x => Math.Round(x.rect.Top / 4)).ThenBy(x => x.rect.Left).ToList();
                for (int i = 0; i < list.Count; i++)
                    Give(list[i].control, list.Count == 1 ? list[i].name : $"{list[i].name} {i + 1}");
            }
        }

        static readonly DependencyProperty EmptyStopProperty =
            DependencyProperty.RegisterAttached("EmptyStop", typeof(bool), typeof(RuntimeLabeler), new PropertyMetadata(false));

        /// <summary>Tab only goes to a list's items, so an empty list was skipped. As in Windows dialogs, it is a Tab stop
        /// of its own until it has items ("Midi outs, list, empty").</summary>
        static void EmptyListTabStop(ListBox list)
        {
            bool made = (bool)list.GetValue(EmptyStopProperty);
            if (list.Items.Count == 0 && !made)
            {
                list.SetValue(EmptyStopProperty, true);
                list.Focusable = true;
                list.IsTabStop = true;
                KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Local);
            }
            else if (list.Items.Count > 0 && made)
            {
                list.ClearValue(EmptyStopProperty);         // items again: the list's own Tab behaviour
                list.ClearValue(UIElement.FocusableProperty);
                list.ClearValue(Control.IsTabStopProperty);
                list.ClearValue(KeyboardNavigation.TabNavigationProperty);
            }
        }

        static void Give(FrameworkElement c, string name)
        {
            AutomationProperties.SetName(c, name);
            c.SetValue(GivenNameProperty, name);
        }

        static void Collect(DependencyObject node, FrameworkElement root, List<(string, Rect)> texts, List<FrameworkElement> controls,
            List<ItemsControl> itemsControls, bool insideControl)
        {
            if (node is UIElement ue && !ue.IsVisible) return;

            bool childInside = insideControl;
            if (node is FrameworkElement fe)
            {
                if (node is TextBlock tb && !insideControl && IsLabelText(tb.Text))
                {
                    var r = Bounds(tb, root);
                    if (r != Rect.Empty) texts.Add((CleanLabel(tb.Text), r));
                }
                else if (node is Label lbl && lbl.Content is string ls && IsLabelText(ls))
                {
                    var r = Bounds(lbl, root);
                    if (r != Rect.Empty) texts.Add((CleanLabel(ls), r));
                }

                // A machine's menu bar: Alt reaches it, as in any Windows program; as a Tab stop it ended the Tab order.
                if (node is Menu mb && mb.IsMainMenu && mb.TemplatedParent == null && KeyboardNavigation.GetTabNavigation(mb) != KeyboardNavigationMode.None)
                {
                    mb.IsTabStop = false;
                    KeyboardNavigation.SetTabNavigation(mb, KeyboardNavigationMode.None);
                }

                // An empty list: Tab only goes to a list's items, so it was skipped; as in Windows dialogs, the list itself
                // is a Tab stop until it has items ("Midi outs, list, empty").
                if (node is ListBox elb && elb.TemplatedParent == null) EmptyListTabStop(elb);

                // A machine's own scroll area: focusable by default, but nothing to say and not a Tab stop.
                if (node is ScrollViewer sv && sv.TemplatedParent == null && sv.Focusable) sv.Focusable = false;

                if (IsNameable(fe)) controls.Add(fe);
                if (node is ItemsControl ic && !(node is MenuBase) && !(node is TreeView)) itemsControls.Add(ic);

                // Text inside controls (button captions, list items, values) is not a label for other controls. A page
                // control's page, a group box's or an expander's content are ordinary windows, though: machine GUIs sit
                // in the parameter window's page control.
                if (node is ButtonBase || node is TextBoxBase || (node is Selector && !(node is TabControl)) || node is RangeBase || node is ListBoxItem ||
                    node is ComboBoxItem || node is TabItem || node is HeaderedItemsControl || node is ToolTip ||
                    node is Knob || node is ParameterSlider || node is NumericUpDown)
                    childInside = true;
            }

            int n = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < n; i++)
                Collect(VisualTreeHelper.GetChild(node, i), root, texts, controls, itemsControls, childInside);
        }

        // ------------------------------------------------------------------ which controls

        static bool IsNameable(FrameworkElement fe)
        {
            if (fe.TemplatedParent != null && !(fe.TemplatedParent is ContentPresenter)) return false;   // parts of a control
            return fe is ComboBox || fe is TextBoxBase || fe is PasswordBox || fe is ListBox || fe is ListView ||
                   (fe is RangeBase && !(fe is ScrollBar) && !(fe is ProgressBar)) ||
                   fe is ButtonBase || fe is Knob || fe is NumericUpDown || fe is ParameterSlider || fe is TabControl || fe is Menu;
        }

        static bool NeedsName(FrameworkElement c)
        {
            string set = AutomationProperties.GetName(c);
            string given = (string)c.GetValue(GivenNameProperty);
            if (!string.IsNullOrWhiteSpace(set) && set != given) return false;      // named by its author
            if (!string.IsNullOrWhiteSpace(given)) return true;                     // ours: refresh
            string peerName = "";
            try { peerName = UIElementAutomationPeer.CreatePeerForElement(c)?.GetName() ?? ""; } catch { }
            return string.IsNullOrWhiteSpace(peerName) || LooksLikeTypeName(peerName);
        }

        // ------------------------------------------------------------------ name sources

        static readonly DependencyProperty[] ValueProperties =
        {
            RangeBase.ValueProperty, Knob.ValueProperty, ParameterSlider.ValueProperty, TextBox.TextProperty,
            Selector.SelectedItemProperty, Selector.SelectedIndexProperty, Selector.SelectedValueProperty, ToggleButton.IsCheckedProperty,
        };

        static string FromData(FrameworkElement c)
        {
            foreach (var dp in ValueProperties)
            {
                var be = BindingOperations.GetBindingExpression(c, dp);
                if (be == null) continue;
                string path = be.ParentBinding?.Path?.Path ?? "";
                object source = be.ResolvedSource ?? c.DataContext;
                string dataName = (source as IDescribedValue)?.Name ?? NameProperty(source);
                if (string.IsNullOrWhiteSpace(dataName)) continue;
                // The value itself ("Value", "Value01"): the parameter's name. Anything else: say which part.
                string leaf = path.Contains('.') ? path.Substring(path.LastIndexOf('.') + 1) : path;
                if (leaf.StartsWith("Value", StringComparison.Ordinal) || dp == RangeBase.ValueProperty || c is Knob || c is ParameterSlider)
                    return dataName;
                string part = Humanize(leaf);
                if (string.IsNullOrEmpty(part)) return dataName;
                // A parameter's own setting ("Cutoff, Locked"); otherwise the data's name is that of something else
                // (the pattern holding a scale), and the setting alone says what the control is.
                return source is IDescribedValue ? $"{dataName}, {part}" : part;
            }
            return null;
        }

        static string NameProperty(object o)
        {
            if (o == null || o is string || o.GetType().IsPrimitive) return null;
            foreach (var prop in new[] { "Name", "DisplayName", "Title", "Header", "Label", "Text" })
            {
                try
                {
                    var pi = o.GetType().GetProperty(prop, BindingFlags.Public | BindingFlags.Instance);
                    if (pi != null && pi.PropertyType == typeof(string) && pi.GetIndexParameters().Length == 0)
                    {
                        var v = pi.GetValue(o) as string;
                        if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                    }
                }
                catch { }
            }
            return null;
        }

        static string FromToolTip(FrameworkElement c)
        {
            var tip = c.ToolTip as string ?? (c.ToolTip as ToolTip)?.Content as string;
            return string.IsNullOrWhiteSpace(tip) || tip.Length > 80 ? null : CleanLabel(tip);
        }

        static string FromCommand(FrameworkElement c)
        {
            if (!(c is ButtonBase b)) return null;
            if (b.Command is RoutedUICommand ui && !string.IsNullOrWhiteSpace(ui.Text)) return ui.Text;
            string path = BindingOperations.GetBinding(c, ButtonBase.CommandProperty)?.Path?.Path;
            if (string.IsNullOrEmpty(path)) return (b.Command as RoutedCommand)?.Name is string rn && rn.Length > 0 ? Humanize(rn) : null;
            return Humanize(path.Substring(path.LastIndexOf('.') + 1));
        }

        /// <summary>The nearest text to the left on the same line, however far (index into texts, or -1).</summary>
        static int RowLabel(Rect c, List<(string text, Rect rect)> texts)
        {
            int best = -1; double bestD = 700;
            for (int i = 0; i < texts.Count; i++)
            {
                var r = texts[i].rect;
                double cy = r.Top + r.Height / 2;
                if (cy < c.Top - 4 || cy > c.Bottom + 4 || r.Right > c.Left + 6) continue;
                double d = c.Left - r.Right;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        /// <summary>The nearest text above that sits over the control's middle or covers it, however far (or -1).</summary>
        static int ColumnLabel(Rect c, List<(string text, Rect rect)> texts)
        {
            int best = -1; double bestD = double.MaxValue, cx = c.Left + c.Width / 2;
            for (int i = 0; i < texts.Count; i++)
            {
                var r = texts[i].rect;
                if (r.Bottom > c.Top + 4) continue;
                double rx = r.Left + r.Width / 2;
                bool over = (cx >= r.Left - 6 && cx <= r.Right + 6) || (rx >= c.Left && rx <= c.Right);
                if (!over) continue;
                double d = c.Top - r.Bottom;
                if (d < bestD) { bestD = d; best = i; }
            }
            if (best >= 0) return best;
            // A wide control only partly under a heading.
            for (int i = 0; i < texts.Count; i++)
            {
                var r = texts[i].rect;
                if (r.Bottom > c.Top + 4 || Math.Min(r.Right, c.Right) - Math.Max(r.Left, c.Left) <= 0) continue;
                double d = c.Top - r.Bottom;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        static readonly Regex GenericElementName = new Regex(@"^(list|listbox|listview|lb|lv|items|combo|combobox|cb)\d*$", RegexOptions.IgnoreCase);

        /// <summary>A list's x:Name ("connectionList" is "Connection list"); labels near lists are rarely theirs.</summary>
        static string FromElementName(FrameworkElement c)
        {
            if (!(c is ListBox) || string.IsNullOrEmpty(c.Name) || GenericElementName.IsMatch(c.Name)) return null;
            return Humanize(c.Name);
        }

        /// <summary>A list with nothing near it: what it lists ("MidiDevices" is "Midi devices").</summary>
        static string FromItemsSource(FrameworkElement c)
        {
            if (!(c is ListBox lb)) return null;
            string path = BindingOperations.GetBinding(lb, ItemsControl.ItemsSourceProperty)?.Path?.Path;
            if (string.IsNullOrEmpty(path)) return null;
            string leaf = Humanize(path.Substring(path.LastIndexOf('.') + 1));
            return string.IsNullOrEmpty(leaf) || LooksLikeTypeName(leaf) ? null : leaf;
        }

        static string FromNearbyText(Rect c, List<(string text, Rect rect)> texts)
        {
            string best = null; double bestD = double.MaxValue;
            // Left, on the same line.
            foreach (var (text, r) in texts)
            {
                double cy = r.Top + r.Height / 2;
                if (cy < c.Top - 4 || cy > c.Bottom + 4 || r.Right > c.Left + 6) continue;
                double d = c.Left - r.Right;
                if (d < 160 && d < bestD) { bestD = d; best = text; }
            }
            if (best != null) return best;
            // Above, overlapping horizontally (a label over the control, or a column heading).
            foreach (var (text, r) in texts)
            {
                if (r.Bottom > c.Top + 4) continue;
                if (Math.Min(r.Right, c.Right + 12) - Math.Max(r.Left, c.Left - 12) <= 0) continue;
                double d = c.Top - r.Bottom;
                if (d < 400 && d < bestD) { bestD = d; best = text; }
            }
            return best;
        }

        // ------------------------------------------------------------------ list items

        static void NameItems(ItemsControl ic)
        {
            if (ic.Items.Count == 0 || ic.Items.Count > 500) return;
            foreach (var item in ic.Items)
            {
                if (item == null || item is UIElement || item is string) continue;
                string shown = item.ToString();
                if (!LooksLikeTypeName(shown)) continue;
                if (!(ic.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement container)) continue;
                string set = AutomationProperties.GetName(container);
                string given = (string)container.GetValue(GivenNameProperty);
                if (!string.IsNullOrWhiteSpace(set) && set != given) continue;
                string name = (item as IDescribedValue)?.Name ?? NameProperty(item) ?? VisibleText(container);
                if (!string.IsNullOrWhiteSpace(name)) Give(container, name);
            }
        }

        static string VisibleText(DependencyObject node)
        {
            var parts = new List<string>();
            void Walk(DependencyObject d)
            {
                if (d is UIElement u && !u.IsVisible) return;
                if (d is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text)) parts.Add(tb.Text.Trim());
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
            }
            Walk(node);
            return parts.Count == 0 ? null : string.Join(", ", parts.Distinct());
        }

        // ------------------------------------------------------------------ helpers

        static Rect Bounds(FrameworkElement e, FrameworkElement root)
        {
            try
            {
                if (e.ActualWidth <= 0 || e.ActualHeight <= 0 || !root.IsAncestorOf(e)) return Rect.Empty;
                return e.TransformToAncestor(root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            }
            catch { return Rect.Empty; }
        }

        static readonly Regex NumberLike = new Regex(@"^[\s\d.,:%+\-x]*(db|hz|khz|ms|s|%)?\s*$", RegexOptions.IgnoreCase);

        static bool IsLabelText(string t) =>
            !string.IsNullOrWhiteSpace(t) && t.Trim().Length <= 40 && !NumberLike.IsMatch(t.Trim()) && t.Trim().Any(char.IsLetter);

        static string CleanLabel(string t) => t.Replace("_", "").Trim().TrimEnd(':').Trim();

        /// <summary>"LoopRecorder.GUI.ConnectionVM": what WPF shows for an object without its own text.</summary>
        public static bool LooksLikeTypeName(string s) =>
            !string.IsNullOrEmpty(s) && Regex.IsMatch(s, @"^[A-Za-z_][\w`]*(\.[A-Za-z_][\w`+\[\],]*){2,}$");   // Namespace.Type; "Env.Mod" is a parameter

        /// <summary>"UndoCommand": "Undo"; "IsLocked": "locked"; "EditFunctionIndex": "edit function".</summary>
        static string Humanize(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            id = Regex.Replace(id, "(Command|Index|Property|Value)$", "");
            if (id.StartsWith("Is") && id.Length > 2 && char.IsUpper(id[2])) id = id.Substring(2);
            if (id == "ParameterVisibile" || id == "ParameterVisible") return "shown";
            string words = Regex.Replace(id, "(?<=[a-z0-9])(?=[A-Z])", " ").Trim();
            if (words.Length == 0) return "";
            return char.ToUpper(words[0], CultureInfo.InvariantCulture) + words.Substring(1).ToLowerInvariant();
        }
    }
}
