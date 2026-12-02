using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// A small modal "type a name" dialog: a labelled text box with the text selected, OK and Cancel.
    /// Enter accepts, Escape cancels; the screen reader reads the title, the label and the text.
    /// </summary>
    public static class TextPrompt
    {
        /// <summary>Returns the entered text, or null when cancelled.</summary>
        public static string? Ask(string title, string label, string initialText)
        {
            var window = new Window
            {
                Title = title,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                MinWidth = 320,
            };
            if (Application.Current?.MainWindow is Window owner && owner.IsVisible && owner != window)
                window.Owner = owner;

            var panel = new StackPanel { Margin = new Thickness(12) };
            var box = new TextBox { Text = initialText ?? "", MinWidth = 280, Margin = new Thickness(0, 4, 0, 12) };
            var caption = new Label { Content = label, Target = box, Padding = new Thickness(0) };
            AutomationProperties.SetName(box, label.Replace("_", "").TrimEnd(':'));
            panel.Children.Add(caption);
            panel.Children.Add(box);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 75, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 75 };
            ok.Click += (s, e) => window.DialogResult = true;
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            window.Content = panel;

            window.Loaded += (s, e) =>
            {
                box.SelectAll();
                Keyboard.Focus(box);
            };

            return window.ShowDialog() == true ? box.Text : null;
        }

        /// <summary>
        /// A dialog with several labelled text boxes (Tab moves between them). Returns the texts in the same
        /// order, or null when cancelled. The first box has focus with its text selected.
        /// </summary>
        public static string[]? AskFields(string title, IReadOnlyList<(string Label, string Text)> fields, Window? owner = null)
        {
            var window = new Window
            {
                Title = title,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                MinWidth = 320,
            };
            owner ??= Application.Current?.MainWindow;
            if (owner != null && owner.IsVisible && owner != window)
                window.Owner = owner;

            var panel = new StackPanel { Margin = new Thickness(12) };
            var boxes = new List<TextBox>();
            foreach (var (label, text) in fields)
            {
                var box = new TextBox { Text = text ?? "", MinWidth = 280, Margin = new Thickness(0, 4, 0, 12) };
                box.GotKeyboardFocus += (s, e) => box.SelectAll();
                var caption = new Label { Content = label, Target = box, Padding = new Thickness(0) };
                AutomationProperties.SetName(box, label.Replace("_", "").TrimEnd(':'));
                panel.Children.Add(caption);
                panel.Children.Add(box);
                boxes.Add(box);
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 75, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 75 };
            ok.Click += (s, e) => window.DialogResult = true;
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            window.Content = panel;

            window.Loaded += (s, e) =>
            {
                if (boxes.Count > 0)
                {
                    boxes[0].SelectAll();
                    Keyboard.Focus(boxes[0]);
                }
            };

            return window.ShowDialog() == true ? boxes.ConvertAll(b => b.Text).ToArray() : null;
        }
    }
}
