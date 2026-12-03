using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReBuzz.Accessibility
{
    /// <summary>
    /// Makes the theme's toolbar (loose XAML, any theme) possible to leave with the keyboard. WPF's ToolBar loops Tab
    /// inside itself, so Tab never left it, and a toolbar holding only its "More toolbar items" button was a dead end.
    /// Tab and Shift+Tab now go through the toolbars and on to the view; Escape goes straight back to the view. The running time displays are kept quiet.
    /// </summary>
    internal static class AccessibleToolBar
    {
        /// <param name="views">The element that holds the views.</param>
        /// <param name="focusView">Moves the focus to the active view.</param>
        public static void Attach(UserControl toolBarControl, FrameworkElement views, Action focusView)
        {
            LetTabLeave(toolBarControl);
            QuietTimeDisplays(toolBarControl);
            toolBarControl.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Escape || Keyboard.Modifiers != ModifierKeys.None)
                    return;
                var focus = Keyboard.FocusedElement as DependencyObject;
                if (Find<MenuBase>(focus) != null)
                    return;     // menus close themselves

                e.Handled = true;
                var bar = Find<ToolBar>(focus);
                if (bar != null && bar.IsOverflowOpen)
                {
                    bar.IsOverflowOpen = false;
                    if (bar.Template?.FindName("OverflowButton", bar) is UIElement overflowButton)
                        overflowButton.Focus();
                    return;
                }
                Leave(toolBarControl, views, focusView);
            };
        }

        static void Leave(UserControl toolBarControl, FrameworkElement views, Action focusView)
        {
            // The toolbars are focus scopes: this returns the focus to where it was in the view.
            Keyboard.Focus(null);
            if (views.IsKeyboardFocusWithin)
                return;

            focusView();
            // A view with nothing to focus (patterns, before there are any) leaves the focus where it was.
            views.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (toolBarControl.IsKeyboardFocusWithin || Keyboard.FocusedElement is null or Window)
                    views.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }), DispatcherPriority.ContextIdle);
        }

        static void LetTabLeave(DependencyObject node)
        {
            if (node is ToolBar bar)
                KeyboardNavigation.SetTabNavigation(bar, KeyboardNavigationMode.Continue);
            foreach (var child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject d)
                    LetTabLeave(d);
        }

        static readonly Dictionary<string, string> timeNames = new()
        {
            ["ElapsedTime"] = "Elapsed time",
            ["CurrentTime"] = "Current time",
            ["LoopTime"] = "Loop time"
        };

        /// <summary>
        /// A text's accessible name is its text, so during play the times sent a screen reader a stream of name
        /// changes. They get a fixed name; the time is their help text, which sends no changes but can be read.
        /// </summary>
        static void QuietTimeDisplays(DependencyObject node)
        {
            if (node is TextBlock text &&
                BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path?.Path is string path &&
                timeNames.TryGetValue(path, out var name))
            {
                AutomationProperties.SetName(text, name);
                text.SetBinding(AutomationProperties.HelpTextProperty, new Binding(nameof(TextBlock.Text)) { Source = text });
            }
            foreach (var child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject d)
                    QuietTimeDisplays(d);
        }

        static T Find<T>(DependencyObject node) where T : DependencyObject
        {
            while (node != null && node is not T)
                node = (node is Visual ? VisualTreeHelper.GetParent(node) : null) ?? LogicalTreeHelper.GetParent(node);
            return node as T;
        }
    }
}
