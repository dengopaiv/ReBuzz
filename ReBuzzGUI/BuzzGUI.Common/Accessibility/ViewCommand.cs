using System;
using System.Collections.Generic;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// One action of a view. The same table drives the menus in the menu bar, the context menus
    /// (Applications key / Shift+F10), the keyboard shortcuts and buttons, so they can never disagree.
    /// </summary>
    public sealed class ViewCommand
    {
        public string Header { get; init; } = "";          // menu text, with _ access key
        public Func<string>? DynamicHeader { get; init; }    // non-null: menu text worked out each time the menu opens
        public string Gesture { get; init; } = "";         // shown in menus, e.g. "Ctrl+Shift+N"
        public Key Key { get; init; } = Key.None;
        public ModifierKeys Modifiers { get; init; } = ModifierKeys.None;
        public Action Execute { get; init; } = () => { };
        public Func<bool> CanExecute { get; init; } = () => true;
        public Func<bool>? IsChecked { get; init; }          // non-null: checkable item (mute, solo, a choice...)
        public bool IsSeparator { get; init; }
        public bool IsHiddenFromMenu { get; init; }          // a second key for a command already in the menu
        public IReadOnlyList<ViewCommand>? Children { get; init; }   // non-null: submenu

        public static ViewCommand Separator => new ViewCommand { IsSeparator = true };

        public static ViewCommand Submenu(string header, params ViewCommand[] children) =>
            new ViewCommand { Header = header, Children = children };

        public bool Matches(KeyEventArgs e) =>
            Key != Key.None && (e.Key == Key || (e.Key == Key.System && e.SystemKey == Key)) && Keyboard.Modifiers == Modifiers;

        /// <summary>All commands with a key, including those in submenus.</summary>
        public static IEnumerable<ViewCommand> Flatten(IEnumerable<ViewCommand> commands)
        {
            foreach (var c in commands)
            {
                if (c.Children != null)
                {
                    foreach (var child in Flatten(c.Children))
                        yield return child;
                }
                else if (!c.IsSeparator)
                {
                    yield return c;
                }
            }
        }

        /// <summary>Runs the first command whose key matches. Returns true if one matched (even if it could not run).</summary>
        public static bool TryExecute(IEnumerable<ViewCommand> commands, KeyEventArgs e)
        {
            foreach (var c in Flatten(commands))
            {
                if (c.Matches(e))
                {
                    if (c.CanExecute())
                        c.Execute();
                    return true;
                }
            }
            return false;
        }

        public static IEnumerable<Control> BuildMenuItems(IEnumerable<ViewCommand> commands)
        {
            foreach (var c in commands)
            {
                if (c.IsSeparator)
                {
                    yield return new Separator();
                    continue;
                }

                if (c.IsHiddenFromMenu)
                    continue;

                var item = new MenuItem { Header = c.DynamicHeader?.Invoke() ?? c.Header };

                if (c.Children != null)
                {
                    foreach (var child in BuildMenuItems(c.Children))
                        item.Items.Add(child);
                    yield return item;
                    continue;
                }

                item.InputGestureText = c.Gesture;
                item.IsCheckable = c.IsChecked != null;
                item.IsEnabled = c.CanExecute();
                if (c.IsChecked != null)
                    item.IsChecked = c.IsChecked();
                if (!string.IsNullOrEmpty(c.Gesture))
                    AutomationProperties.SetAcceleratorKey(item, c.Gesture);

                var command = c;
                item.Click += (s, e) =>
                {
                    // Run after the menu has closed and focus has returned to where it was.
                    item.Dispatcher.BeginInvoke(new Action(() => { if (command.CanExecute()) command.Execute(); }),
                        System.Windows.Threading.DispatcherPriority.Input);
                };
                yield return item;
            }
        }

        /// <summary>A context menu that is rebuilt each time it opens, so enabled and checked states are current.</summary>
        public static ContextMenu MakeContextMenu(IReadOnlyList<ViewCommand> commands)
        {
            var menu = new ContextMenu();
            menu.Opened += (s, e) =>
            {
                menu.Items.Clear();
                foreach (var item in BuildMenuItems(commands))
                    menu.Items.Add(item);
            };
            menu.Items.Add(new MenuItem());   // placeholder so the menu can open; replaced in Opened
            return menu;
        }
    }
}
