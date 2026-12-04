using BuzzGUI.Common.Accessibility;
using BuzzGUI.Interfaces;
using ReBuzz.Core;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace ReBuzz.Accessibility
{
    /// <summary>
    /// A screen reader friendly replacement for the graphical machine view.
    ///
    /// The graphical view is a free-form canvas of boxes and wires, which a screen reader cannot
    /// describe. This view shows the same song graph as three panes:
    ///   Machines    - every machine with its type and state
    ///   Connections - inputs and outputs of the selected machine, with volume and pan
    ///   Parameters  - sliders for the selected machine's global and track parameters
    /// Ctrl+Tab / Ctrl+Shift+Tab move between the panes (F6 stays "play from cursor"), Tab moves through every control and wraps around.
    /// Every action is in the Machine menu and in the context menus (Applications key, Shift+F10).
    /// Insert is avoided as a shortcut because it is the NVDA and JAWS modifier key.
    /// All editing goes through IMachineGraph, so everything stays undoable and in sync with the
    /// graphical view.
    /// </summary>
    internal sealed class AccessibleMachineView : UserControl
    {
        public const string KeyboardHelp =
            "Machine menu or Applications key for all actions. Control+Tab moves between machines, connections and parameters. " +
            "Control+Shift+N new machine, Delete removes it, Control+T connect output, Control+M mute, Enter goes to parameters. " +
            "Shift+arrows select several machines; Control+X, C and V cut, copy and paste them, Control+D clones.";

        readonly ReBuzzCore buzz;
        readonly IMachineGraph graph;

        readonly ObservableCollection<MachineItem> machines = new();
        readonly ObservableCollection<ConnectionItem> connections = new();

        readonly ListBox machineList;
        readonly ListBox connectionList;
        readonly DescribedSlider volumeSlider;
        readonly DescribedSlider panSlider;
        readonly StackPanel parameterPanel;
        readonly GroupBox parameterGroup;
        readonly TextBlock parameterHeader;
        readonly List<Action> parameterUnsubscribers = new();
        DescribedSlider lastFocusedParameter;

        bool selectNextAddedMachine;
        bool updatingConnectionSliders;

        public IReadOnlyList<ViewCommand> MachineCommands { get; }

        /// <summary>Raised when the selected machine or the state of any machine changes (for menu checkmarks).</summary>
        public event Action StateChanged;
        public IReadOnlyList<ViewCommand> ConnectionCommands { get; }

        public AccessibleMachineView(ReBuzzCore buzz)
        {
            this.buzz = buzz;
            graph = buzz.Song;
            Focusable = false;
            AutomationProperties.SetName(this, "Machine list view");

            // Tab and Shift+Tab go through every control of this view and wrap around.
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.None);   // Ctrl+Tab is ours (pane switching)

            Func<bool> hasMachine = () => SelectedMachine != null;
            Func<bool> hasConnection = () => SelectedConnection != null;
            Func<bool> hasDeletable = () => SelectedMachines.Any(m => !IsMaster(m));

            MachineCommands = new List<ViewCommand>
            {
                new() { Header = "_New machine...", Gesture = "Ctrl+Shift+N", Key = Key.N, Modifiers = ModifierKeys.Control | ModifierKeys.Shift, Execute = NewMachine },
                new() { Header = "Re_name...", Gesture = "Ctrl+R", Key = Key.R, Modifiers = ModifierKeys.Control, Execute = RenameSelectedMachine, CanExecute = hasMachine },
                new() { Header = "_Delete", Gesture = "Delete", Execute = DeleteSelectedMachine, CanExecute = hasDeletable },
                ViewCommand.Separator,
                // Ctrl+X/C/V are the main window's Edit commands; it passes them to ClipboardCommand.
                new() { Header = "C_ut", Gesture = "Ctrl+X", Execute = CutSelected, CanExecute = hasDeletable },
                new() { Header = "_Copy", Gesture = "Ctrl+C", Execute = CopySelected, CanExecute = hasDeletable },
                new() { Header = "_Paste", Gesture = "Ctrl+V", Execute = PasteMachines, CanExecute = ClipboardHasMachines },
                new() { Header = "C_lone", Gesture = "Ctrl+D", Key = Key.D, Modifiers = ModifierKeys.Control, Execute = () => CloneSelected(false), CanExecute = hasDeletable },
                new() { Header = "Clone w_ith patterns", Gesture = "Ctrl+Shift+D", Key = Key.D, Modifiers = ModifierKeys.Control | ModifierKeys.Shift, Execute = () => CloneSelected(true), CanExecute = hasDeletable },
                ViewCommand.Separator,
                new() { Header = "Connect output _to...", Gesture = "Ctrl+T", Key = Key.T, Modifiers = ModifierKeys.Control, Execute = () => ConnectSelected(outgoing: true), CanExecute = hasMachine },
                new() { Header = "Connect input _from...", Gesture = "Ctrl+Shift+T", Key = Key.T, Modifiers = ModifierKeys.Control | ModifierKeys.Shift, Execute = () => ConnectSelected(outgoing: false), CanExecute = hasMachine },
                ViewCommand.Separator,
                new() { Header = "_Mute", Gesture = "Ctrl+M", Key = Key.M, Modifiers = ModifierKeys.Control, Execute = () => ToggleSelected(m => m.IsMuted = !m.IsMuted), CanExecute = hasMachine, IsChecked = () => SelectedMachine?.IsMuted == true },
                new() { Header = "_Solo", Gesture = "Ctrl+L", Key = Key.L, Modifiers = ModifierKeys.Control, Execute = () => ToggleSelected(m => m.IsSoloed = !m.IsSoloed), CanExecute = hasMachine, IsChecked = () => SelectedMachine?.IsSoloed == true },
                new() { Header = "_Bypass", Gesture = "Ctrl+B", Key = Key.B, Modifiers = ModifierKeys.Control, Execute = () => ToggleSelected(m => m.IsBypassed = !m.IsBypassed), CanExecute = hasMachine, IsChecked = () => SelectedMachine?.IsBypassed == true },
                ViewCommand.Separator,
                new() { Header = "_Edit patterns", Gesture = "Ctrl+E", Key = Key.E, Modifiers = ModifierKeys.Control, Execute = EditPatternsOfSelected, CanExecute = hasMachine },
                new() { Header = "Pa_rameters", Gesture = "Enter", Execute = () => FocusPane(Pane.Parameters), CanExecute = hasMachine },
                new() { Header = "Machine _window", Gesture = "Ctrl+W", Key = Key.W, Modifiers = ModifierKeys.Control, Execute = OpenMachineWindow, CanExecute = hasMachine },
                ViewCommand.Separator,
                new() { Header = "Resc_an machines", Execute = RescanMachines },
                ViewCommand.Separator,
                new() { Header = "Ne_xt pane", Gesture = "Ctrl+Tab", Execute = () => CyclePane(+1) },
                new() { Header = "Pre_vious pane", Gesture = "Ctrl+Shift+Tab", Execute = () => CyclePane(-1) },
            };

            ConnectionCommands = new List<ViewCommand>
            {
                new() { Header = "_Go to connected machine", Gesture = "Ctrl+G", Key = Key.G, Modifiers = ModifierKeys.Control, Execute = GoToConnectedMachine, CanExecute = hasConnection },
                new() { Header = "_Volume and pan", Gesture = "Enter", Execute = () => volumeSlider.Focus(), CanExecute = hasConnection },
                new() { Header = "_Disconnect", Gesture = "Delete", Execute = DisconnectSelected, CanExecute = hasConnection },
            };

            var root = new Grid { Margin = new Thickness(6) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });

            // ---- Machines pane: list first, then its buttons (that is also the Tab order)
            // Extended: Shift+arrows and Ctrl+Space select several machines (for cut, copy, clone and delete);
            // the connections and parameters show the first selected one.
            machineList = new ListBox { ItemsSource = machines, DisplayMemberPath = nameof(MachineItem.Description), SelectionMode = SelectionMode.Extended };
            machineList.ItemContainerStyle = NamedItemStyle(nameof(MachineItem.Description));
            AutomationProperties.SetName(machineList, "Machines");
            AutomationProperties.SetHelpText(machineList, KeyboardHelp);
            TextSearch.SetTextPath(machineList, nameof(MachineItem.Name));
            machineList.SelectionChanged += (s, e) => OnSelectedMachineChanged();
            machineList.PreviewKeyDown += MachineList_PreviewKeyDown;
            machineList.ContextMenu = MakeContextMenu(MachineCommands);

            var machineButtons = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            var buttonHeaders = new[] { "_New machine...", "Re_name...", "_Delete", "Connect output _to...", "Connect input _from...", "_Mute", "_Solo", "_Bypass", "_Edit patterns", "Machine _window" };
            foreach (var c in MachineCommands.Where(c => !c.IsSeparator && buttonHeaders.Contains(c.Header)))
                machineButtons.Children.Add(MakeButton(c));

            AddColumn(root, 0, "Machines", machineList, machineButtons);

            // ---- Connections pane
            connectionList = new ListBox { ItemsSource = connections, DisplayMemberPath = nameof(ConnectionItem.Description) };
            connectionList.ItemContainerStyle = NamedItemStyle(nameof(ConnectionItem.Description));
            AutomationProperties.SetName(connectionList, "Connections");
            AutomationProperties.SetHelpText(connectionList, "Inputs and outputs of the selected machine. Enter: volume and pan. Control+G: go to the connected machine. Delete: disconnect.");
            connectionList.SelectionChanged += (s, e) => UpdateConnectionSliders();
            connectionList.PreviewKeyDown += ConnectionList_PreviewKeyDown;
            connectionList.ContextMenu = MakeContextMenu(ConnectionCommands);

            volumeSlider = new DescribedSlider
            {
                Minimum = 0,
                Maximum = 0xfffe,
                SmallChange = 0x4000 / 32,
                LargeChange = 0x4000 / 4,
                IsEnabled = false,
                Describer = v => Describe.Volume((int)v)
            };
            AutomationProperties.SetName(volumeSlider, "Volume");
            volumeSlider.ValueChanged += (s, e) => SetConnectionParameter(0, (int)e.NewValue);

            panSlider = new DescribedSlider
            {
                Minimum = 0,
                Maximum = 0x8000,
                SmallChange = 0x8000 / 50,
                LargeChange = 0x8000 / 10,
                IsEnabled = false,
                Describer = v => Describe.Pan((int)v)
            };
            AutomationProperties.SetName(panSlider, "Pan");
            panSlider.ValueChanged += (s, e) => SetConnectionParameter(1, (int)e.NewValue);

            var connectionControls = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            connectionControls.Children.Add(new Label { Content = "Volume", Target = volumeSlider, Padding = new Thickness(0, 4, 0, 2) });
            connectionControls.Children.Add(volumeSlider);
            connectionControls.Children.Add(new Label { Content = "Pan", Target = panSlider, Padding = new Thickness(0, 4, 0, 2) });
            connectionControls.Children.Add(panSlider);
            var disconnectButton = MakeButton(ConnectionCommands.First(c => c.Header == "_Disconnect"));
            disconnectButton.HorizontalAlignment = HorizontalAlignment.Left;
            connectionControls.Children.Add(disconnectButton);

            AddColumn(root, 1, "Connections", connectionList, connectionControls);

            // ---- Parameters pane: a named group, so screen readers announce it when focus enters
            parameterHeader = new TextBlock { Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
            parameterPanel = new StackPanel();
            var parameterScroll = new ScrollViewer
            {
                Content = parameterPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false
            };
            var parameterDock = new DockPanel();
            DockPanel.SetDock(parameterHeader, Dock.Top);
            parameterDock.Children.Add(parameterHeader);
            parameterDock.Children.Add(parameterScroll);
            parameterGroup = new GroupBox { Header = "Parameters", Content = parameterDock, Margin = new Thickness(4, 0, 0, 0), Focusable = false };
            parameterGroup.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
                {
                    FocusPane(Pane.Machines);
                    e.Handled = true;
                }
            };
            Grid.SetColumn(parameterGroup, 2);
            root.Children.Add(parameterGroup);

            Content = root;

            graph.MachineAdded += Graph_MachineAdded;
            graph.MachineRemoved += Graph_MachineRemoved;
            graph.ConnectionAdded += c => RefreshAfterConnectionChange();
            graph.ConnectionRemoved += c => RefreshAfterConnectionChange();

            foreach (var m in graph.Machines)
                AddMachineItem(m);

            if (machines.Count > 0)
                machineList.SelectedIndex = 0;

            PreviewKeyDown += View_PreviewKeyDown;
        }

        // ------------------------------------------------------------------ public

        /// <summary>Moves keyboard focus into the view (to the selected machine).</summary>
        public void FocusMachineList() => FocusPane(Pane.Machines);

        public IMachine SelectedMachine => (machineList.SelectedItem as MachineItem)?.Machine;

        /// <summary>Cut, copy or paste (Ctrl+X/C/V, which the main window handles) on the selected machines.</summary>
        public void ClipboardCommand(BuzzCommand cmd)
        {
            switch (cmd)
            {
                case BuzzCommand.Cut: CutSelected(); break;
                case BuzzCommand.Copy: CopySelected(); break;
                case BuzzCommand.Paste: PasteMachines(); break;
            }
        }

        /// <summary>All selected machines, in list order.</summary>
        IReadOnlyList<IMachine> SelectedMachines =>
            machines.Where(i => machineList.SelectedItems.Contains(i)).Select(i => i.Machine).ToList();

        IMachineConnection SelectedConnection => (connectionList.SelectedItem as ConnectionItem)?.Connection;

        static bool IsMaster(IMachine m) => m.DLL?.Info?.Type == MachineType.Master;

        // ------------------------------------------------------------------ panes

        enum Pane { Machines, Connections, Parameters }

        Pane CurrentPane()
        {
            if (parameterGroup.IsKeyboardFocusWithin) return Pane.Parameters;
            if (connectionList.IsKeyboardFocusWithin || volumeSlider.IsKeyboardFocused || panSlider.IsKeyboardFocused ||
                (Keyboard.FocusedElement is DependencyObject d && IsInConnectionsColumn(d)))
                return Pane.Connections;
            return Pane.Machines;
        }

        bool IsInConnectionsColumn(DependencyObject d)
        {
            for (var o = d; o != null; o = System.Windows.Media.VisualTreeHelper.GetParent(o))
                if (o is FrameworkElement fe && Grid.GetColumn(fe) == 1 && fe.Parent == Content)
                    return true;
            return false;
        }

        /// <summary>Ctrl+Tab: next pane. Ctrl+Shift+Tab: previous pane.</summary>
        public void CyclePane(int direction)
        {
            var order = new[] { Pane.Machines, Pane.Connections, Pane.Parameters };
            int i = Array.IndexOf(order, CurrentPane());
            for (int step = 1; step <= order.Length; step++)
            {
                var next = order[((i + direction * step) % order.Length + order.Length) % order.Length];
                if (FocusPane(next))
                    return;
            }
        }

        bool FocusPane(Pane pane)
        {
            switch (pane)
            {
                case Pane.Machines:
                    if (machineList.SelectedIndex < 0 && machines.Count > 0)
                        machineList.SelectedIndex = 0;
                    FocusSelectedItem(machineList);
                    return true;

                case Pane.Connections:
                    if (connections.Count == 0)
                    {
                        // An empty list is still a valid stop: the screen reader says "Connections list, empty".
                        connectionList.Focus();
                        return true;
                    }
                    FocusSelectedItem(connectionList);
                    return true;

                case Pane.Parameters:
                    var sliders = parameterPanel.Children.OfType<DescribedSlider>().ToList();
                    if (sliders.Count == 0)
                    {
                        ScreenReader.Announce(parameterHeader.Text);
                        return false;
                    }
                    var target = lastFocusedParameter != null && sliders.Contains(lastFocusedParameter) ? lastFocusedParameter : sliders[0];
                    target.Focus();
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ layout helpers

        static Style NamedItemStyle(string path)
        {
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding(path)));
            return style;
        }

        static void AddColumn(Grid root, int column, string label, ListBox list, UIElement below)
        {
            // Grid rows instead of a DockPanel so that the visual tree order (= Tab order) is
            // label, list, controls below the list.
            var g = new Grid { Margin = new Thickness(0, 0, 4, 0) };
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var l = new Label { Content = label, Target = list, Padding = new Thickness(0, 0, 0, 2) };
            Grid.SetRow(l, 0);
            Grid.SetRow(list, 1);
            Grid.SetRow(below, 2);
            g.Children.Add(l);
            g.Children.Add(list);
            g.Children.Add(below);

            Grid.SetColumn(g, column);
            root.Children.Add(g);
        }

        static Button MakeButton(ViewCommand c)
        {
            // No access key on buttons: Alt+letter belongs to the menu bar.
            var b = new Button
            {
                Content = c.Header.Replace("_", ""),
                Margin = new Thickness(0, 0, 4, 4),
                Padding = new Thickness(6, 1, 6, 1),
            };
            if (!string.IsNullOrEmpty(c.Gesture))
            {
                b.ToolTip = c.Gesture;
                AutomationProperties.SetAcceleratorKey(b, c.Gesture);
            }
            b.Click += (s, e) => { if (c.CanExecute()) c.Execute(); };
            return b;
        }

        internal static ContextMenu MakeContextMenu(IReadOnlyList<ViewCommand> commands) => ViewCommand.MakeContextMenu(commands);

        internal static void FocusSelectedItem(ListBox list)
        {
            if (list.SelectedIndex < 0)
            {
                list.Focus();
                return;
            }
            list.UpdateLayout();
            list.ScrollIntoView(list.SelectedItem);
            if (list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) is ListBoxItem item)
                item.Focus();
            else
                list.Focus();
        }

        Window OwnerWindow => Window.GetWindow(this);

        // ------------------------------------------------------------------ keyboard

        void View_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;

            // Pane switching
            if (e.Key == Key.Tab && mods == ModifierKeys.Control)
            {
                CyclePane(+1);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Tab && mods == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                CyclePane(-1);
                e.Handled = true;
                return;
            }

            if (mods == ModifierKeys.None)
            {
                // Escape from anywhere in the view (buttons, sliders, connections) returns to the machine list.
                if (e.Key == Key.Escape && !(machineList.IsKeyboardFocusWithin))
                {
                    FocusPane(Pane.Machines);
                    e.Handled = true;
                }
                return;
            }

            foreach (var c in MachineCommands.Concat(ConnectionCommands))
            {
                if (!c.IsSeparator && c.Matches(e))
                {
                    if (c.CanExecute())
                        c.Execute();
                    e.Handled = true;
                    return;
                }
            }
        }

        void MachineList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None)
                return;

            switch (e.Key)
            {
                case Key.Insert:        // kept for sighted users; screen reader users use Ctrl+Shift+N
                    NewMachine();
                    e.Handled = true;
                    break;
                case Key.Delete:
                    DeleteSelectedMachine();
                    e.Handled = true;
                    break;
                case Key.Enter:
                    FocusPane(Pane.Parameters);
                    e.Handled = true;
                    break;
            }
        }

        void ConnectionList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None)
                return;

            switch (e.Key)
            {
                case Key.Delete:
                    DisconnectSelected();
                    e.Handled = true;
                    break;
                case Key.Enter when volumeSlider.IsEnabled:
                    volumeSlider.Focus();
                    e.Handled = true;
                    break;
                case Key.Escape:
                    FocusPane(Pane.Machines);
                    e.Handled = true;
                    break;
            }
        }

        // ------------------------------------------------------------------ graph events

        MachineItem AddMachineItem(IMachine m)
        {
            var item = new MachineItem(m);
            item.PropertyChanged += (s, e) => StateChanged?.Invoke();
            machines.Add(item);
            return item;
        }

        void Graph_MachineAdded(IMachine m)
        {
            var item = AddMachineItem(m);
            if (selectNextAddedMachine)
            {
                selectNextAddedMachine = false;
                machineList.SelectedItem = item;
                if (IsKeyboardFocusWithin)
                    FocusSelectedItem(machineList);
            }
            RefreshDescriptions();
        }

        void Graph_MachineRemoved(IMachine m)
        {
            int index = machines.ToList().FindIndex(x => x.Machine == m);
            if (index < 0)
                return;

            bool wasSelected = machineList.SelectedIndex == index;
            bool hadFocus = machineList.IsKeyboardFocusWithin;
            machines[index].Dispose();
            machines.RemoveAt(index);

            if (wasSelected && machines.Count > 0)
            {
                machineList.SelectedIndex = Math.Min(index, machines.Count - 1);
                if (hadFocus)
                    FocusSelectedItem(machineList);
            }
            RefreshDescriptions();
        }

        void RefreshAfterConnectionChange()
        {
            RefreshDescriptions();
            RebuildConnections();
        }

        void RefreshDescriptions()
        {
            foreach (var item in machines)
                item.Refresh();
        }

        // ------------------------------------------------------------------ selection

        void OnSelectedMachineChanged()
        {
            RebuildConnections();
            RebuildParameters();
            StateChanged?.Invoke();
        }

        void RebuildConnections()
        {
            var selectedConnection = SelectedConnection;
            bool hadFocus = connectionList.IsKeyboardFocusWithin;
            foreach (var c in connections) c.Dispose();
            connections.Clear();

            var m = SelectedMachine;
            if (m != null)
            {
                foreach (var c in m.Inputs) connections.Add(new ConnectionItem(c, incoming: true));
                foreach (var c in m.Outputs) connections.Add(new ConnectionItem(c, incoming: false));
            }

            var again = connections.FirstOrDefault(c => c.Connection == selectedConnection);
            if (again != null) connectionList.SelectedItem = again;
            else if (connections.Count > 0) connectionList.SelectedIndex = 0;

            // An empty ListBox is skipped by Tab; make the list itself a stop then,
            // so the screen reader can say "Connections, list, empty".
            connectionList.IsTabStop = connections.Count == 0;

            if (hadFocus)
                FocusPane(Pane.Connections);

            UpdateConnectionSliders();
        }

        void UpdateConnectionSliders()
        {
            var c = SelectedConnection;
            updatingConnectionSliders = true;
            try
            {
                volumeSlider.IsEnabled = c != null;
                panSlider.IsEnabled = c != null && c.HasPan;
                volumeSlider.Value = c?.Amp ?? 0;
                panSlider.Value = c?.Pan ?? 0x4000;
            }
            finally
            {
                updatingConnectionSliders = false;
            }
        }

        void SetConnectionParameter(int index, int value)
        {
            if (updatingConnectionSliders)
                return;

            var item = connectionList.SelectedItem as ConnectionItem;
            var c = item?.Connection;
            if (c == null)
                return;

            int old = index == 0 ? c.Amp : c.Pan;
            if (old != value)
                graph.SetConnectionParameter(c, index, old, value);

            item.Refresh();
        }

        // ------------------------------------------------------------------ parameters

        void RebuildParameters()
        {
            foreach (var unsubscribe in parameterUnsubscribers) unsubscribe();
            parameterUnsubscribers.Clear();
            parameterPanel.Children.Clear();
            lastFocusedParameter = null;

            var m = SelectedMachine;
            if (m == null)
            {
                parameterGroup.Header = "Parameters";
                parameterHeader.Text = "No machine selected";
                return;
            }

            parameterGroup.Header = $"Parameters of {m.Name}";
            AutomationProperties.SetName(parameterGroup, $"Parameters of {m.Name}");

            int count = 0;
            foreach (var group in m.ParameterGroups)
            {
                if (group.Type == ParameterGroupType.Input)
                    continue;   // connection volume and pan live in the connections pane

                int tracks = group.Type == ParameterGroupType.Track ? group.TrackCount : 1;
                for (int track = 0; track < tracks; track++)
                {
                    foreach (var p in group.Parameters)
                    {
                        if (!IsEditable(p))
                            continue;

                        AddParameterSlider(p, track, group.Type == ParameterGroupType.Track ? track + 1 : 0);
                        count++;
                    }
                }
            }

            parameterHeader.Text = count == 0
                ? $"{m.Name} has no adjustable parameters."
                : $"{Describe.Count(count, "parameter")}. Arrows adjust, Page Up and Page Down in larger steps, Home and End for minimum and maximum. Escape returns to the machine list.";
        }

        static bool IsEditable(IParameter p) =>
            p.Type != ParameterType.Internal && p.Type != ParameterType.Note && p.MaxValue > p.MinValue;

        void AddParameterSlider(IParameter p, int track, int trackNumber)
        {
            var name = ParameterNames.Spoken(p, track);   // "Amp Env, Decay" for sub-parameters named " - Decay"
            if (trackNumber > 0) name = $"Track {trackNumber} {name}";

            int range = p.MaxValue - p.MinValue;
            var slider = new DescribedSlider
            {
                Minimum = p.MinValue,
                Maximum = p.MaxValue,
                SmallChange = 1,
                LargeChange = Math.Max(1, range / 16),
                IsSnapToTickEnabled = true,
                TickFrequency = 1,
                Value = Clamp(p.GetValue(track), p),
                Describer = v => DescribeParameterValue(p, (int)v),
                Margin = new Thickness(0, 0, 0, 6)
            };
            AutomationProperties.SetName(slider, name);
            if (!string.IsNullOrWhiteSpace(p.Description) && p.Description != p.Name)
                AutomationProperties.SetHelpText(slider, p.Description);
            slider.GotKeyboardFocus += (s, e) => lastFocusedParameter = slider;

            bool updatingFromMachine = false;
            slider.ValueChanged += (s, e) =>
            {
                if (updatingFromMachine)
                    return;
                int v = (int)Math.Round(e.NewValue);
                if (p.GetValue(track) != v)
                    p.SetValue(track, v);
            };

            Action<IParameter, int> valueChanged = (param, t) =>
            {
                if (t != track)
                    return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    updatingFromMachine = true;
                    slider.Value = Clamp(p.GetValue(track), p);
                    updatingFromMachine = false;
                }));
            };
            p.SubscribeEvents(track, valueChanged, null);
            parameterUnsubscribers.Add(() => p.UnsubscribeEvents(track, valueChanged, null));

            parameterPanel.Children.Add(new Label { Content = name, Target = slider, Padding = new Thickness(0, 2, 0, 0) });
            parameterPanel.Children.Add(slider);
        }

        static int Clamp(int v, IParameter p) => v == p.NoValue ? p.DefValue : Math.Max(p.MinValue, Math.Min(p.MaxValue, v));

        static string DescribeParameterValue(IParameter p, int v)
        {
            string desc = null;
            try { desc = p.DescribeValue(v); } catch { }
            return string.IsNullOrWhiteSpace(desc) ? v.ToString() : desc;
        }

        // ------------------------------------------------------------------ commands

        void RescanMachines()
        {
            ScreenReader.Announce("Scanning machines, this can take a while");
            // After the announcement is out: the scan keeps the window busy.
            Dispatcher.BeginInvoke(new Action(() => buzz.ExecuteCommand(BuzzCommand.RescanMachinesAndInstruments)),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        void NewMachine()
        {
            var choices = new List<ChooserWindow.Choice>();
            CollectMachineChoices(buzz.MachineIndex, new List<string>(), choices);

            var chosen = ChooserWindow.Show(OwnerWindow, "New machine", choices, "_Search machines:");
            if (chosen == null)
                return;

            var (x, y) = FreePosition();
            selectNextAddedMachine = true;
            graph.CreateMachine((int)chosen.Value, x, y);
        }

        static void CollectMachineChoices(IMenuItem menu, List<string> path, List<ChooserWindow.Choice> into)
        {
            if (menu?.Children == null)
                return;

            foreach (var item in menu.Children)
            {
                if (item == null || item.IsSeparator || item.IsLabel || string.IsNullOrWhiteSpace(item.Text))
                    continue;

                var children = item.Children;
                if (children != null && children.Any())
                {
                    path.Add(item.Text);
                    CollectMachineChoices(item, path, into);
                    path.RemoveAt(path.Count - 1);
                }
                else if (item.IsEnabled)
                {
                    into.Add(new ChooserWindow.Choice(item.Text, item.ID, string.Join(" / ", path)));
                }
            }
        }

        /// <summary>Finds a canvas position (range about -1..1) that is not on top of another machine.</summary>
        (float, float) FreePosition()
        {
            var taken = graph.Machines.Select(m => m.Position).ToList();
            for (float y = -0.8f; y <= 0.8f; y += 0.2f)
            {
                for (float x = -0.8f; x <= 0.8f; x += 0.25f)
                {
                    if (taken.All(p => Math.Abs(p.Item1 - x) > 0.15f || Math.Abs(p.Item2 - y) > 0.1f))
                        return (x, y);
                }
            }
            return (0f, 0f);
        }

        void DeleteSelectedMachine()
        {
            var selected = SelectedMachines;
            if (selected.Count == 0)
                return;

            var deletable = selected.Where(m => !IsMaster(m)).ToList();
            if (deletable.Count == 0)
            {
                ScreenReader.Announce("The master machine cannot be deleted");
                return;
            }

            graph.DeleteMachines(deletable);
        }

        // ------------------------------------------------------------------ clipboard and clone
        // Same format as the graphical machine view (a template as text), so machines copied in one view
        // paste in the other, and between songs.

        static string Names(IReadOnlyList<IMachine> ms) =>
            ms.Count <= 3 ? string.Join(", ", ms.Select(m => m.Name)) : Describe.Count(ms.Count, "machine");

        BuzzGUI.Common.Templates.Template MakeTemplate(IReadOnlyList<IMachine> ms, bool withPatterns) =>
            new(ms, Enumerable.Empty<IMachineGroup>(),
                withPatterns ? BuzzGUI.Common.Templates.TemplatePatternMode.PatternsAndSequences : BuzzGUI.Common.Templates.TemplatePatternMode.NoPatterns,
                BuzzGUI.Common.Templates.TemplateWavetableMode.NoWavetable, BuzzGUI.Common.Templates.TemplateMIDIBindingsMode.NoBindings);

        /// <summary>Puts the machines on the clipboard; false (and spoken) when that failed.</summary>
        bool CopyToClipboard(IReadOnlyList<IMachine> ms)
        {
            try
            {
                using var stream = new System.IO.MemoryStream();
                MakeTemplate(ms, true).Save(stream);
                stream.Position = 0;
                BuzzGUI.Common.ClipboardEx.SetText(new System.IO.StreamReader(stream).ReadToEnd());
                return true;
            }
            catch (Exception e)
            {
                ScreenReader.Announce("Copy failed: " + e.Message);
                return false;
            }
        }

        List<IMachine> CopyableSelection()
        {
            var ms = SelectedMachines.Where(m => !IsMaster(m)).ToList();
            if (ms.Count == 0)
                ScreenReader.Announce(SelectedMachines.Count > 0 ? "The master machine cannot be copied" : "No machine selected");
            return ms;
        }

        void CopySelected()
        {
            var ms = CopyableSelection();
            if (ms.Count > 0 && CopyToClipboard(ms))
                ScreenReader.Announce("Copied " + Names(ms));
        }

        void CutSelected()
        {
            var ms = CopyableSelection();
            if (ms.Count == 0 || !CopyToClipboard(ms))
                return;
            // "Removed ..." follows from the song announcer.
            ScreenReader.Announce("Cut " + Names(ms));
            graph.DeleteMachines(ms);
        }

        static bool ClipboardHasMachines() =>
            BuzzGUI.Common.Templates.Template.IsValidTemplateString(BuzzGUI.Common.ClipboardEx.GetText());

        void PasteMachines()
        {
            var text = BuzzGUI.Common.ClipboardEx.GetText();
            if (!BuzzGUI.Common.Templates.Template.IsValidTemplateString(text))
            {
                ScreenReader.Announce("The clipboard has no machines");
                return;
            }
            try
            {
                var t = BuzzGUI.Common.Templates.Template.LoadFromString(text);
                SelectNew(t.Paste(graph, (IMachineGroupGraph)graph, new Point(double.NaN, double.NaN)).Item1);
            }
            catch (Exception e)
            {
                ScreenReader.Announce("Paste failed: " + Reason(e));
            }
        }

        void CloneSelected(bool withPatterns)
        {
            var ms = CopyableSelection();
            if (ms.Count == 0)
                return;
            try
            {
                SelectNew(MakeTemplate(ms, withPatterns).Paste(graph, (IMachineGroupGraph)graph, new Point(double.NaN, double.NaN)).Item1);
            }
            catch (Exception e)
            {
                ScreenReader.Announce("Clone failed: " + Reason(e));
            }
        }

        /// <summary>Template.Paste says "Machine missing: X" when X is not installed.</summary>
        static string Reason(Exception e) =>
            e.Message.StartsWith("Machine missing: ") ? e.Message.Substring(17) + " is not installed" : e.Message;

        /// <summary>Selects the machines just pasted or cloned ("Added ..." is spoken by the song announcer).</summary>
        void SelectNew(IEnumerable<IMachine> created)
        {
            var items = machines.Where(i => created.Contains(i.Machine)).ToList();
            if (items.Count == 0)
                return;
            bool hadFocus = IsKeyboardFocusWithin;
            machineList.SelectedItems.Clear();
            foreach (var i in items)
                machineList.SelectedItems.Add(i);
            if (hadFocus)
                FocusSelectedItem(machineList);
        }

        void RenameSelectedMachine()
        {
            var m = SelectedMachine;
            if (m == null)
                return;

            var p = ScreenCenter();
            m.ShowDialog(MachineDialog.Rename, p.x, p.y);
            RefreshDescriptions();
            FocusSelectedItem(machineList);
        }

        (int x, int y) ScreenCenter()
        {
            var w = OwnerWindow;
            if (w == null)
                return (200, 200);
            return ((int)(w.Left + w.ActualWidth / 2), (int)(w.Top + w.ActualHeight / 2));
        }

        void ConnectSelected(bool outgoing)
        {
            var m = SelectedMachine;
            if (m == null)
                return;

            var candidates = graph.Machines
                .Where(other => other != m)
                .Where(other => outgoing ? graph.CanConnectMachines(m, other) : graph.CanConnectMachines(other, m))
                .OrderBy(other => IsMaster(other) ? 0 : 1)
                .ThenBy(other => other.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(other => new ChooserWindow.Choice(other.Name, other, Describe.MachineType(other)))
                .ToList();

            var title = outgoing ? $"Connect {m.Name} to" : $"Connect to {m.Name} from";
            var chosen = ChooserWindow.Show(OwnerWindow, title, candidates);
            if (chosen?.Value is not IMachine target)
                return;

            var src = outgoing ? m : target;
            var dst = outgoing ? target : m;
            graph.ConnectMachines(src, dst, new[] { 0 }, new[] { 0 }, 0x4000, 0x4000);
            FocusSelectedItem(machineList);
        }

        void DisconnectSelected()
        {
            if (SelectedConnection is IMachineConnection c)
                graph.DisconnectMachines(c);
            else
                ScreenReader.Announce("No connection selected");
        }

        /// <summary>Follows the selected connection to the machine at its other end.</summary>
        void GoToConnectedMachine()
        {
            if (connectionList.SelectedItem is not ConnectionItem item)
                return;

            var target = item.Incoming ? item.Connection.Source : item.Connection.Destination;
            var targetItem = machines.FirstOrDefault(x => x.Machine == target);
            if (targetItem == null)
                return;

            machineList.SelectedItem = targetItem;
            FocusPane(Pane.Machines);
        }

        void ToggleSelected(Action<IMachine> toggle)
        {
            var m = SelectedMachine;
            if (m == null)
                return;
            toggle(m);
            (machineList.SelectedItem as MachineItem)?.Refresh();
        }

        void EditPatternsOfSelected()
        {
            var m = SelectedMachine;
            if (m == null)
                return;

            if (m.Patterns.Count == 0)
                m.CreatePattern("00", 16);

            buzz.SetPatternEditorMachine(m);
            if (m.Patterns.Count > 0)
                buzz.SetPatternEditorPattern(m.Patterns[0]);
            buzz.ActiveView = BuzzView.PatternView;
        }

        void OpenMachineWindow()
        {
            var m = SelectedMachine;
            if (m == null)
                return;
            var p = ScreenCenter();
            m.ShowDialog(MachineDialog.Parameters, p.x, p.y);
        }

        // ------------------------------------------------------------------ item view models

        sealed class MachineItem : INotifyPropertyChanged, IDisposable
        {
            public IMachine Machine { get; }
            public string Name => Machine.Name;
            public string Description => Describe.Machine(Machine);

            public event PropertyChangedEventHandler PropertyChanged;

            public MachineItem(IMachine m)
            {
                Machine = m;
                m.PropertyChanged += Machine_PropertyChanged;
            }

            void Machine_PropertyChanged(object sender, PropertyChangedEventArgs e) => Refresh();

            public void Refresh()
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Description)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            }

            public void Dispose() => Machine.PropertyChanged -= Machine_PropertyChanged;

            public override string ToString() => Description;
        }

        sealed class ConnectionItem : INotifyPropertyChanged, IDisposable
        {
            public IMachineConnection Connection { get; }
            public bool Incoming { get; }

            public string Description => (Incoming ? "Input " : "Output ") + Describe.Connection(Connection, Incoming);

            public event PropertyChangedEventHandler PropertyChanged;

            public ConnectionItem(IMachineConnection c, bool incoming)
            {
                Connection = c;
                Incoming = incoming;
                c.PropertyChanged += Connection_PropertyChanged;
            }

            void Connection_PropertyChanged(object sender, PropertyChangedEventArgs e) => Refresh();

            public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Description)));

            public void Dispose() => Connection.PropertyChanged -= Connection_PropertyChanged;

            public override string ToString() => Description;
        }
    }
}
