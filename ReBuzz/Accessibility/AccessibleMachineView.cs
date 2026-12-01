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
    /// describe. This view shows the same song graph as three ordinary lists:
    ///   Machines  - every machine with its type and state
    ///   Connections - inputs and outputs of the selected machine, with volume and pan
    ///   Parameters  - sliders for the selected machine's global and track parameters
    /// All editing goes through IMachineGraph, so everything stays undoable and stays in sync
    /// with the graphical view.
    /// </summary>
    internal sealed class AccessibleMachineView : UserControl
    {
        public const string KeyboardHelp =
            "Machine list keys: Insert new machine, Delete removes it, Control+R rename, " +
            "Control+T connect output to, Control+Shift+T connect input from, " +
            "Control+M mute, Control+L solo, Control+B bypass, " +
            "Control+E edit patterns, Control+W open the machine's own window, " +
            "Enter moves to its parameters. Alt+M, Alt+O and Alt+A jump to the machines, connections and parameters lists.";

        readonly ReBuzzCore buzz;
        readonly IMachineGraph graph;

        readonly ObservableCollection<MachineItem> machines = new();
        readonly ObservableCollection<ConnectionItem> connections = new();

        readonly ListBox machineList;
        readonly ListBox connectionList;
        readonly DescribedSlider volumeSlider;
        readonly DescribedSlider panSlider;
        readonly StackPanel parameterPanel;
        readonly TextBlock parameterHeader;
        readonly List<Action> parameterUnsubscribers = new();

        bool selectNextAddedMachine;
        bool updatingConnectionSliders;

        public AccessibleMachineView(ReBuzzCore buzz)
        {
            this.buzz = buzz;
            graph = buzz.Song;
            Focusable = false;
            AutomationProperties.SetName(this, "Accessible machine view");

            var grid = new Grid { Margin = new Thickness(6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });

            // ---- Machines column
            machineList = new ListBox { ItemsSource = machines, DisplayMemberPath = nameof(MachineItem.Description) };
            machineList.ItemContainerStyle = NamedItemStyle(nameof(MachineItem.Description));
            AutomationProperties.SetName(machineList, "Machines");
            AutomationProperties.SetHelpText(machineList, KeyboardHelp);
            TextSearch.SetTextPath(machineList, nameof(MachineItem.Name));
            machineList.SelectionChanged += (s, e) => OnSelectedMachineChanged();
            machineList.PreviewKeyDown += MachineList_PreviewKeyDown;

            var machineButtons = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            machineButtons.Children.Add(MakeButton("_New machine...", "Insert", NewMachine));
            machineButtons.Children.Add(MakeButton("_Delete", "Delete", DeleteSelectedMachine));
            machineButtons.Children.Add(MakeButton("_Rename...", "Control+R", RenameSelectedMachine));
            machineButtons.Children.Add(MakeButton("Connect _to...", "Control+T", () => ConnectSelected(outgoing: true)));
            machineButtons.Children.Add(MakeButton("Connect _from...", "Control+Shift+T", () => ConnectSelected(outgoing: false)));
            machineButtons.Children.Add(MakeButton("M_ute", "Control+M", () => ToggleSelected(m => m.IsMuted = !m.IsMuted)));
            machineButtons.Children.Add(MakeButton("_Solo", "Control+L", () => ToggleSelected(m => m.IsSoloed = !m.IsSoloed)));
            machineButtons.Children.Add(MakeButton("_Bypass", "Control+B", () => ToggleSelected(m => m.IsBypassed = !m.IsBypassed)));
            machineButtons.Children.Add(MakeButton("_Edit patterns", "Control+E", EditPatternsOfSelected));
            machineButtons.Children.Add(MakeButton("Machine _window", "Control+W", OpenMachineWindow));

            var machineColumn = Column("_Machines", machineList, machineButtons);
            Grid.SetColumn(machineColumn, 0);
            grid.Children.Add(machineColumn);

            // ---- Connections column
            connectionList = new ListBox { ItemsSource = connections, DisplayMemberPath = nameof(ConnectionItem.Description) };
            connectionList.ItemContainerStyle = NamedItemStyle(nameof(ConnectionItem.Description));
            AutomationProperties.SetName(connectionList, "Connections");
            AutomationProperties.SetHelpText(connectionList, "Inputs and outputs of the selected machine. Delete disconnects. Enter moves to the volume slider.");
            connectionList.SelectionChanged += (s, e) => UpdateConnectionSliders();
            connectionList.PreviewKeyDown += ConnectionList_PreviewKeyDown;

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
            connectionControls.Children.Add(LabelFor("_Volume", volumeSlider));
            connectionControls.Children.Add(volumeSlider);
            connectionControls.Children.Add(LabelFor("_Pan", panSlider));
            connectionControls.Children.Add(panSlider);
            connectionControls.Children.Add(MakeButton("Dis_connect", "Delete", DisconnectSelected));

            var connectionColumn = Column("C_onnections", connectionList, connectionControls);
            Grid.SetColumn(connectionColumn, 1);
            grid.Children.Add(connectionColumn);

            // ---- Parameters column
            parameterHeader = new TextBlock { Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
            parameterPanel = new StackPanel();
            AutomationProperties.SetName(parameterPanel, "Parameters");
            var parameterScroll = new ScrollViewer
            {
                Content = parameterPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false
            };
            var paramLabel = new Label { Content = "P_arameters", Padding = new Thickness(0, 0, 0, 2) };
            paramLabel.MouseDown += (s, e) => FocusFirstParameter();
            var parameterColumn = new DockPanel { Margin = new Thickness(4, 0, 0, 0) };
            DockPanel.SetDock(paramLabel, Dock.Top);
            DockPanel.SetDock(parameterHeader, Dock.Top);
            parameterColumn.Children.Add(paramLabel);
            parameterColumn.Children.Add(parameterHeader);
            parameterColumn.Children.Add(parameterScroll);
            Grid.SetColumn(parameterColumn, 2);
            grid.Children.Add(parameterColumn);

            // Alt+A for the parameter area (a Label can only target a single element).
            AccessKeyManager.Register("a", paramLabel);
            AccessKeyManager.AddAccessKeyPressedHandler(paramLabel, (s, e) => { FocusFirstParameter(); e.Handled = true; });

            Content = grid;

            graph.MachineAdded += Graph_MachineAdded;
            graph.MachineRemoved += Graph_MachineRemoved;
            graph.ConnectionAdded += c => RefreshAfterConnectionChange();
            graph.ConnectionRemoved += c => RefreshAfterConnectionChange();

            foreach (var m in graph.Machines)
                machines.Add(new MachineItem(m));

            if (machines.Count > 0)
                machineList.SelectedIndex = 0;

            PreviewKeyDown += View_PreviewKeyDown;
        }

        // ------------------------------------------------------------------ public

        /// <summary>Moves keyboard focus into the view (to the selected machine).</summary>
        public void FocusMachineList()
        {
            if (machineList.SelectedIndex < 0 && machines.Count > 0)
                machineList.SelectedIndex = 0;
            FocusSelectedItem(machineList);
        }

        public IMachine SelectedMachine => (machineList.SelectedItem as MachineItem)?.Machine;

        // ------------------------------------------------------------------ layout helpers

        static Style NamedItemStyle(string path)
        {
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding(path)));
            return style;
        }

        static Label LabelFor(string text, UIElement target) =>
            new Label { Content = text, Target = target, Padding = new Thickness(0, 4, 0, 2) };

        static DockPanel Column(string label, ListBox list, UIElement below)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 0, 4, 0) };
            var l = LabelFor(label, list);
            DockPanel.SetDock(l, Dock.Top);
            DockPanel.SetDock(below, Dock.Bottom);
            dp.Children.Add(l);
            dp.Children.Add(below);
            dp.Children.Add(list);
            return dp;
        }

        static Button MakeButton(string text, string shortcut, Action action)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(6, 1, 6, 1) };
            if (!string.IsNullOrEmpty(shortcut))
            {
                b.ToolTip = shortcut;
                AutomationProperties.SetAcceleratorKey(b, shortcut);
            }
            b.Click += (s, e) => action();
            return b;
        }

        static void FocusSelectedItem(ListBox list)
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
            bool ctrl = mods == ModifierKeys.Control;
            bool ctrlShift = mods == (ModifierKeys.Control | ModifierKeys.Shift);

            if (ctrl || ctrlShift)
            {
                Action action = e.Key switch
                {
                    Key.T when ctrl => () => ConnectSelected(outgoing: true),
                    Key.T when ctrlShift => () => ConnectSelected(outgoing: false),
                    Key.R when ctrl => RenameSelectedMachine,
                    Key.M when ctrl => () => ToggleSelected(m => m.IsMuted = !m.IsMuted),
                    Key.L when ctrl => () => ToggleSelected(m => m.IsSoloed = !m.IsSoloed),
                    Key.B when ctrl => () => ToggleSelected(m => m.IsBypassed = !m.IsBypassed),
                    Key.E when ctrl => EditPatternsOfSelected,
                    Key.W when ctrl => OpenMachineWindow,
                    _ => null
                };

                if (action != null)
                {
                    action();
                    e.Handled = true;
                }
            }
        }

        void MachineList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None)
                return;

            switch (e.Key)
            {
                case Key.Insert:
                    NewMachine();
                    e.Handled = true;
                    break;
                case Key.Delete:
                    DeleteSelectedMachine();
                    e.Handled = true;
                    break;
                case Key.Enter:
                    FocusFirstParameter();
                    e.Handled = true;
                    break;
            }
        }

        void ConnectionList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None)
                return;

            if (e.Key == Key.Delete)
            {
                DisconnectSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && volumeSlider.IsEnabled)
            {
                volumeSlider.Focus();
                e.Handled = true;
            }
        }

        // ------------------------------------------------------------------ graph events

        void Graph_MachineAdded(IMachine m)
        {
            var item = new MachineItem(m);
            machines.Add(item);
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
        }

        void RebuildConnections()
        {
            var selectedConnection = (connectionList.SelectedItem as ConnectionItem)?.Connection;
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

            UpdateConnectionSliders();
        }

        void UpdateConnectionSliders()
        {
            var c = (connectionList.SelectedItem as ConnectionItem)?.Connection;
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

            var m = SelectedMachine;
            if (m == null)
            {
                parameterHeader.Text = "No machine selected";
                return;
            }

            int count = 0;
            foreach (var group in m.ParameterGroups)
            {
                if (group.Type == ParameterGroupType.Input)
                    continue;   // connection volume and pan live in the connections list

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
                : $"{m.Name}: {Describe.Count(count, "parameter")}. Arrows adjust, Page Up and Page Down in larger steps, Home and End for minimum and maximum.";
        }

        static bool IsEditable(IParameter p) =>
            p.Type != ParameterType.Internal && p.Type != ParameterType.Note && p.MaxValue > p.MinValue;

        void AddParameterSlider(IParameter p, int track, int trackNumber)
        {
            var name = p.GetDisplayName(track);
            if (string.IsNullOrWhiteSpace(name)) name = p.Name;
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

        void FocusFirstParameter()
        {
            var first = parameterPanel.Children.OfType<DescribedSlider>().FirstOrDefault();
            if (first != null)
                first.Focus();
            else
                ScreenReader.Announce(parameterHeader.Text);
        }

        // ------------------------------------------------------------------ commands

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
            var m = SelectedMachine;
            if (m == null)
                return;

            if (m.DLL?.Info?.Type == MachineType.Master)
            {
                ScreenReader.Announce("The master machine cannot be deleted");
                return;
            }

            graph.DeleteMachines(new[] { m });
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
                .OrderBy(other => other.DLL?.Info?.Type == MachineType.Master ? 0 : 1)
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
            if (connectionList.SelectedItem is ConnectionItem item)
                graph.DisconnectMachines(item.Connection);
            else
                ScreenReader.Announce("No connection selected");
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
            readonly bool incoming;

            public string Description => (incoming ? "Input " : "Output ") + Describe.Connection(Connection, incoming);

            public event PropertyChangedEventHandler PropertyChanged;

            public ConnectionItem(IMachineConnection c, bool incoming)
            {
                Connection = c;
                this.incoming = incoming;
                c.PropertyChanged += Connection_PropertyChanged;
            }

            void Connection_PropertyChanged(object sender, PropertyChangedEventArgs e) => Refresh();

            public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Description)));

            public void Dispose() => Connection.PropertyChanged -= Connection_PropertyChanged;

            public override string ToString() => Description;
        }
    }
}
