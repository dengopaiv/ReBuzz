using BuzzGUI.Common.Accessibility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ReBuzz.Accessibility
{
    /// <summary>
    /// A small searchable list dialog: type to filter, arrows to move, Enter to choose, Escape to cancel.
    /// Used for "New machine", "Connect to" and similar choices.
    /// </summary>
    internal sealed class ChooserWindow : Window
    {
        public sealed class Choice
        {
            public Choice(string text, object value, string detail = null)
            {
                Text = text;
                Value = value;
                Detail = detail;
            }

            public string Text { get; }
            public string Detail { get; }
            public object Value { get; }

            public override string ToString() => string.IsNullOrEmpty(Detail) ? Text : Text + ", " + Detail;
        }

        readonly IReadOnlyList<Choice> allChoices;
        readonly TextBox searchBox;
        readonly ListBox list;
        readonly TextBlock countText;

        public Choice Selected { get; private set; }

        ChooserWindow(string title, IReadOnlyList<Choice> choices, string searchLabel)
        {
            allChoices = choices;
            Title = title;
            Width = 520;
            Height = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.CanResizeWithGrip;

            var root = new DockPanel { Margin = new Thickness(8) };

            var searchLabelCtl = new Label { Content = searchLabel };
            searchBox = new TextBox { Margin = new Thickness(0, 0, 0, 6) };
            searchLabelCtl.Target = searchBox;
            AutomationProperties.SetName(searchBox, "Search");
            AutomationProperties.SetHelpText(searchBox, "Type to filter. Down arrow moves to the list. Enter chooses, Escape cancels.");
            DockPanel.SetDock(searchLabelCtl, Dock.Top);
            DockPanel.SetDock(searchBox, Dock.Top);

            countText = new TextBlock { Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(countText, Dock.Top);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
            ok.Click += (s, e) => Accept();
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            DockPanel.SetDock(buttons, Dock.Bottom);

            list = new ListBox();
            AutomationProperties.SetName(list, title);
            list.MouseDoubleClick += (s, e) => Accept();
            list.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Accept(); e.Handled = true; }
            };

            root.Children.Add(searchLabelCtl);
            root.Children.Add(searchBox);
            root.Children.Add(countText);
            root.Children.Add(buttons);
            root.Children.Add(list);
            Content = root;

            searchBox.TextChanged += (s, e) => Filter(announce: true);
            searchBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Down && list.Items.Count > 0)
                {
                    if (list.SelectedIndex < 0) list.SelectedIndex = 0;
                    FocusSelectedItem();
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter)
                {
                    if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
                    Accept();
                    e.Handled = true;
                }
            };

            // Start in the search box (Window activation would otherwise focus the list).
            FocusManager.SetFocusedElement(this, searchBox);
            Loaded += (s, e) => Filter(announce: false);
            ContentRendered += (s, e) => Keyboard.Focus(searchBox);
        }

        void Filter(bool announce)
        {
            var words = searchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var matches = allChoices
                .Where(c => words.All(w => c.ToString().Contains(w, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            list.ItemsSource = matches;
            if (matches.Count > 0) list.SelectedIndex = 0;

            countText.Text = matches.Count == 1 ? "1 match" : $"{matches.Count} matches";
            if (announce)
                ScreenReader.Announce(matches.Count == 0 ? "No matches" : countText.Text + ", first " + matches[0]);
        }

        void FocusSelectedItem()
        {
            list.UpdateLayout();
            var item = list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) as ListBoxItem;
            if (item != null) item.Focus(); else list.Focus();
        }

        void Accept()
        {
            if (list.SelectedItem is Choice c)
            {
                Selected = c;
                DialogResult = true;
            }
        }

        /// <summary>Shows the chooser and returns the chosen value, or null when cancelled.</summary>
        public static Choice Show(Window owner, string title, IReadOnlyList<Choice> choices, string searchLabel = "_Search:")
        {
            if (choices.Count == 0)
            {
                ScreenReader.Announce(title + ": nothing to choose from");
                return null;
            }

            var w = new ChooserWindow(title, choices, searchLabel) { Owner = owner };
            return w.ShowDialog() == true ? w.Selected : null;
        }
    }
}
