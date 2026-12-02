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
    }
}
