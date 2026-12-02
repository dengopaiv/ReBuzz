using BuzzGUI.Common;
using BuzzGUI.Common.Accessibility;
using BuzzGUI.Interfaces;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace EnvelopeBlock
{
    /// <summary>
    /// The keyboard and screen reader editor of an Envelope Block machine. Three panes, switched with
    /// Ctrl+Tab: Patterns, Envelope slots (six per pattern) and Points (the shared
    /// <see cref="EnvelopeEditorElement"/>). Every action is in the menu bar and in each pane's context menu,
    /// with its key. Changes show up at once in the envelopes drawn in the sequence editor, and changes made
    /// there with the mouse show up here. Ctrl+Z / Ctrl+Y undo and redo edits made in this window.
    ///
    /// Opened by Enter on an Envelope Block pattern in the sequence editor, by "Edit Envelopes" in its menu,
    /// and by the button in the machine's own window.
    /// </summary>
    sealed class EnvelopeEditorWindow : Window
    {
        static readonly Dictionary<EnvelopeBlockMachine, EnvelopeEditorWindow> openWindows = new();

        readonly EnvelopeBlockMachine machine;
        readonly ListBox patternList = new() { MinWidth = 160 };
        readonly ListBox slotList = new() { MinWidth = 280 };
        readonly EnvelopeEditorElement points;
        readonly Menu menuBar = new();
        readonly List<ListBoxItem> slotItems = new();
        readonly IReadOnlyList<ViewCommand> patternCommands, slotCommands;

        int patternIndex = -1;     // index into MachineState.Patterns
        bool refreshQueued;
        bool rebuildingPatterns;

        EditHistory History => machine.AccessibleHistory;
        IMachine Machine => machine.host.Machine;
        EnvelopeBlockMachine.PatternDataData? PatternData => patternIndex >= 0 ? machine.MachineState.Patterns[patternIndex] : null;
        int Slot => Math.Max(0, slotList.SelectedIndex);
        EnvelopeBlockMachine.EnvelopeParameter? Envelope => PatternData?.Envelopes[Slot];
        bool SlotAssigned => Envelope != null && Envelope.MachineName != "";
        IPattern? CurrentPattern => (patternList.SelectedItem as ListBoxItem)?.Tag as IPattern;

        /// <summary>Opens (or brings to front) the editor of <paramref name="machine"/>, showing <paramref name="pattern"/>.</summary>
        public static void Open(EnvelopeBlockMachine machine, IPattern? pattern)
        {
            if (!openWindows.TryGetValue(machine, out var w))
            {
                w = new EnvelopeEditorWindow(machine);
                openWindows[machine] = w;
                w.Closed += (s, e) => openWindows.Remove(machine);
                w.Show();
            }
            else
            {
                if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                w.Activate();
            }
            w.ShowPattern(pattern);
            w.Dispatcher.BeginInvoke(new Action(() => FocusSelected(w.slotList)), DispatcherPriority.Input);
        }

        EnvelopeEditorWindow(EnvelopeBlockMachine machine)
        {
            this.machine = machine;
            Width = 960;
            Height = 440;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            if (Application.Current?.MainWindow is Window main && main != this && main.IsVisible)
                Owner = main;

            points = new EnvelopeEditorElement(History) { Margin = new Thickness(4) };
            points.LeaveRequested += () => FocusSelected(slotList);
            points.Edited += QueueRefresh;

            patternCommands = BuildPatternCommands();
            slotCommands = BuildSlotCommands();

            // ---- layout
            var root = new DockPanel();
            DockPanel.SetDock(menuBar, Dock.Top);
            root.Children.Add(menuBar);
            AddMenu("_Pattern", () => patternCommands);
            AddMenu("_Slot", () => slotCommands);
            AddMenu("P_oint", () => points.Commands);

            var grid = new Grid { Margin = new Thickness(6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(Pane("P_atterns", patternList, 0));
            grid.Children.Add(Pane("Envelope _slots", slotList, 1));
            grid.Children.Add(Pane("Poi_nts", points, 2));
            root.Children.Add(grid);
            Content = root;

            AutomationProperties.SetName(patternList, "Patterns");
            AutomationProperties.SetHelpText(patternList, "Patterns of this Envelope Block. Enter goes to the envelope slots. Ctrl+Tab switches panes.");
            AutomationProperties.SetName(slotList, "Envelope slots");
            AutomationProperties.SetHelpText(slotList, "Six envelopes per pattern, each automating one parameter. Enter edits the points, or assigns a parameter to an empty slot. Applications key for slot commands.");
            patternList.ContextMenu = ViewCommand.MakeContextMenu(patternCommands);
            slotList.ContextMenu = ViewCommand.MakeContextMenu(slotCommands);

            for (int i = 0; i < EnvelopeBlockMachine.MAX_ENVELOPE_BOX_PARAMS; i++)
            {
                var item = new ListBoxItem();
                slotItems.Add(item);
                slotList.Items.Add(item);
            }
            slotList.SelectedIndex = 0;

            patternList.SelectionChanged += (s, e) =>
            {
                if (rebuildingPatterns) return;
                SelectPatternIndex(CurrentPattern);
            };
            slotList.SelectionChanged += (s, e) => UpdateEditorSource();

            KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.None);   // Ctrl+Tab is ours (panes)
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
            PreviewKeyDown += Window_PreviewKeyDown;
            patternList.PreviewKeyDown += PatternList_PreviewKeyDown;
            slotList.PreviewKeyDown += SlotList_PreviewKeyDown;

            // ---- follow changes made elsewhere
            machine.PropertyChanged += Machine_PropertyChanged;
            Machine.PatternAdded += Machine_PatternsChanged;
            Machine.PatternRemoved += Machine_PatternsChanged;
            Machine.PropertyChanged += HostMachine_PropertyChanged;
            Global.Buzz.PropertyChanged += Buzz_PropertyChanged;
            Closed += (s, e) =>
            {
                machine.PropertyChanged -= Machine_PropertyChanged;
                Machine.PatternAdded -= Machine_PatternsChanged;
                Machine.PatternRemoved -= Machine_PatternsChanged;
                Machine.PropertyChanged -= HostMachine_PropertyChanged;
                Global.Buzz.PropertyChanged -= Buzz_PropertyChanged;
                Owner?.Activate();
            };

            RebuildPatternList(null);
        }

        static FrameworkElement Pane(string label, FrameworkElement content, int column)
        {
            var panel = new DockPanel { Margin = new Thickness(0, 0, 6, 0) };
            var caption = new Label { Content = label, Target = content, Padding = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(caption, Dock.Top);
            panel.Children.Add(caption);
            panel.Children.Add(content);
            Grid.SetColumn(panel, column);
            return panel;
        }

        void AddMenu(string header, Func<IReadOnlyList<ViewCommand>> commands)
        {
            var top = new MenuItem { Header = header };
            top.Items.Add(new MenuItem());   // placeholder so it opens; rebuilt each time
            top.SubmenuOpened += (s, e) =>
            {
                if (e.OriginalSource != top) return;
                top.Items.Clear();
                foreach (var item in ViewCommand.BuildMenuItems(commands()))
                    top.Items.Add(item);
            };
            menuBar.Items.Add(top);
        }

        // ------------------------------------------------------------------ patterns

        string PatternText(IPattern p)
        {
            int index = machine.GetPatternIndex(p.Name);
            var data = index >= 0 ? machine.MachineState.Patterns[index] : null;
            int assigned = data?.Envelopes.Count(e => e != null && e.MachineName != "") ?? 0;
            string text = $"{p.Name}, {p.Length} ticks, " + (assigned == 0 ? "no envelopes" : assigned == 1 ? "1 envelope" : $"{assigned} envelopes");
            if (data?.PatternDisabled == true) text += ", disabled";
            return text;
        }

        void RebuildPatternList(IPattern? select)
        {
            select ??= CurrentPattern;
            rebuildingPatterns = true;
            try
            {
                patternList.Items.Clear();
                foreach (var p in Machine.Patterns)
                {
                    var item = new ListBoxItem { Content = PatternText(p), Tag = p };
                    patternList.Items.Add(item);
                    if (p == select) patternList.SelectedItem = item;
                }
                if (patternList.SelectedIndex < 0 && patternList.Items.Count > 0)
                    patternList.SelectedIndex = 0;
            }
            finally
            {
                rebuildingPatterns = false;
            }
            SelectPatternIndex(CurrentPattern);
        }

        void ShowPattern(IPattern? pattern)
        {
            if (pattern == null) return;
            var item = patternList.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag == pattern);
            if (item == null)
                RebuildPatternList(pattern);
            else
                patternList.SelectedItem = item;
        }

        void SelectPatternIndex(IPattern? pattern)
        {
            patternIndex = pattern == null ? -1 : machine.GetPatternIndexOrCreate(pattern);
            if (patternIndex >= 0)
                machine.UpdateAllEnvPoints(patternIndex);
            Title = pattern == null ? $"Envelopes - {Machine.Name} - no patterns" : $"Envelopes - {Machine.Name} - pattern {pattern.Name}";
            UpdateSlotTexts();
            UpdateEditorSource();
        }

        // ------------------------------------------------------------------ slots

        void UpdateSlotTexts()
        {
            for (int i = 0; i < slotItems.Count; i++)
            {
                string text = patternIndex < 0 ? $"Slot {i + 1}, no pattern" : EnvelopeBlockPointSource.DescribeSlot(machine, patternIndex, i, true);
                if (!Equals(slotItems[i].Content, text))
                {
                    slotItems[i].Content = text;
                    AutomationProperties.SetName(slotItems[i], text);
                }
            }
        }

        void UpdateEditorSource()
        {
            var current = points.Source as EnvelopeBlockPointSource;
            if (current != null && current.PatternIndex == patternIndex && current.Slot == Slot)
            {
                points.Refresh();
                return;
            }
            points.Source = patternIndex < 0 ? null : new EnvelopeBlockPointSource(machine, patternIndex, Slot);
        }

        // ------------------------------------------------------------------ refreshing after changes

        void QueueRefresh()
        {
            if (refreshQueued) return;
            refreshQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                refreshQueued = false;
                if (patternIndex >= 0 && machine.MachineState.Patterns[patternIndex] == null)
                {
                    RebuildPatternList(null);
                    return;
                }
                UpdateSlotTexts();
                foreach (ListBoxItem item in patternList.Items)
                    if (item.Tag is IPattern p)
                    {
                        string text = PatternText(p);
                        if (!Equals(item.Content, text)) { item.Content = text; AutomationProperties.SetName(item, text); }
                    }
                points.Refresh();
            }), DispatcherPriority.Background);
        }

        void Machine_PropertyChanged(object? sender, PropertyChangedEventArgs e) => QueueRefresh();

        void HostMachine_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "Patterns" || e.PropertyName == "Name")
                Dispatcher.BeginInvoke(new Action(() => RebuildPatternList(null)), DispatcherPriority.Background);
        }

        void Machine_PatternsChanged(IPattern p) =>
            Dispatcher.BeginInvoke(new Action(() => RebuildPatternList(null)), DispatcherPriority.Background);

        void Buzz_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "BPM" || e.PropertyName == "TPB")
                QueueRefresh();
        }

        // ------------------------------------------------------------------ undoable slot and pattern edits

        void RestoreSlot(int pi, int slot, EnvelopeBlockMachine.EnvelopeParameter snapshot)
        {
            var data = machine.MachineState.Patterns[pi];
            if (data == null) return;
            lock (EnvelopeBlockMachine.syncLock)
                data.Envelopes[slot] = snapshot.Clone();
            machine.UpdateSpline(pi, slot);
            machine.EnvelopesChanged(pi);
            QueueRefresh();
        }

        /// <summary>Changes the current slot as one undoable edit and speaks <paramref name="spoken"/>.</summary>
        void EditSlot(string description, Action<EnvelopeBlockMachine.EnvelopeParameter> change, Func<string> spoken)
        {
            var env = Envelope;
            if (env == null) { ScreenReader.Announce("No pattern"); return; }
            int pi = patternIndex, slot = Slot;
            var before = env.Clone();
            lock (EnvelopeBlockMachine.syncLock)
                change(env);
            if (env.MachineName != "")
                machine.UpdateEnvPoints(pi, slot);
            machine.UpdateSpline(pi, slot);
            var after = machine.MachineState.Patterns[pi].Envelopes[slot].Clone();
            History.Add(description, () => RestoreSlot(pi, slot, before), () => RestoreSlot(pi, slot, after));
            machine.EnvelopesChanged(pi);
            UpdateSlotTexts();
            UpdateEditorSource();
            points.Refresh();
            ScreenReader.Announce(spoken());
        }

        /// <summary>Changes the whole pattern (copy from another pattern) as one undoable edit.</summary>
        void EditPattern(string description, Action change, Func<string> spoken)
        {
            var data = PatternData;
            if (data == null) { ScreenReader.Announce("No pattern"); return; }
            int pi = patternIndex;
            var before = SnapshotPattern(data);
            change();
            for (int i = 0; i < EnvelopeBlockMachine.MAX_ENVELOPE_BOX_PARAMS; i++)
                if (data.Envelopes[i].MachineName != "")
                    machine.UpdateEnvPoints(pi, i);
            var after = SnapshotPattern(data);
            History.Add(description, () => RestorePattern(pi, before), () => RestorePattern(pi, after));
            machine.EnvelopesChanged(pi);
            QueueRefresh();
            UpdateEditorSource();
            ScreenReader.Announce(spoken());
        }

        sealed record PatternSnapshot(EnvelopeBlockMachine.EnvelopeParameter[] Envelopes, bool Disabled, bool SnapToTick, bool SnapToBeat);

        static PatternSnapshot SnapshotPattern(EnvelopeBlockMachine.PatternDataData d) =>
            new(d.Envelopes.Select(e => e.Clone()).ToArray(), d.PatternDisabled, d.SnapToTick, d.SnapToBeat);

        void RestorePattern(int pi, PatternSnapshot s)
        {
            var data = machine.MachineState.Patterns[pi];
            if (data == null) return;
            lock (EnvelopeBlockMachine.syncLock)
                data.Envelopes = s.Envelopes.Select(e => e.Clone()).ToArray();
            data.PatternDisabled = s.Disabled;
            data.SnapToTick = s.SnapToTick;
            data.SnapToBeat = s.SnapToBeat;
            machine.EnvelopesChanged(pi);
            QueueRefresh();
            UpdateEditorSource();
        }

        // ------------------------------------------------------------------ commands

        IReadOnlyList<ViewCommand> BuildPatternCommands()
        {
            bool HasPattern() => PatternData != null;
            return new[]
            {
                new ViewCommand { Header = "_Go to envelope slots", Gesture = "Enter", Execute = () => FocusSelected(slotList), CanExecute = HasPattern },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Disable envelopes in this pattern", IsChecked = () => PatternData?.PatternDisabled == true, CanExecute = HasPattern,
                    Execute = () => EditPattern("disable pattern", () => PatternData!.PatternDisabled ^= true,
                        () => PatternData!.PatternDisabled ? "Envelopes of this pattern disabled" : "Envelopes of this pattern enabled") },
                new ViewCommand { Header = "_Copy assignments from...", CanExecute = () => HasPattern() && Machine.Patterns.Count > 1, Execute = () => CopyFrom(false) },
                new ViewCommand { Header = "Copy _all from...", CanExecute = () => HasPattern() && Machine.Patterns.Count > 1, Execute = () => CopyFrom(true) },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Show all envelopes in the sequence editor", CanExecute = HasPattern, Execute = () => SetAllVisible(true) },
                new ViewCommand { Header = "_Hide all envelopes in the sequence editor", CanExecute = HasPattern, Execute = () => SetAllVisible(false) },
                new ViewCommand { Header = "Mouse snaps to _tick", IsChecked = () => PatternData?.SnapToTick == true, CanExecute = HasPattern,
                    Execute = () => { var d = PatternData!; d.SnapToTick ^= true; if (d.SnapToTick) d.SnapToBeat = false; machine.RaisePropertyUpdateAllMenus();
                        ScreenReader.Announce(d.SnapToTick ? "Mouse snaps to ticks" : "Mouse snapping off"); } },
                new ViewCommand { Header = "Mouse snaps to _beat", IsChecked = () => PatternData?.SnapToBeat == true, CanExecute = HasPattern,
                    Execute = () => { var d = PatternData!; d.SnapToBeat ^= true; if (d.SnapToBeat) d.SnapToTick = false; machine.RaisePropertyUpdateAllMenus();
                        ScreenReader.Announce(d.SnapToBeat ? "Mouse snaps to beats" : "Mouse snapping off"); } },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Undo", Gesture = "Ctrl+Z", Execute = () => ScreenReader.Announce(UndoRedo(true)), CanExecute = () => History.CanUndo },
                new ViewCommand { Header = "_Redo", Gesture = "Ctrl+Y", Execute = () => ScreenReader.Announce(UndoRedo(false)), CanExecute = () => History.CanRedo },
                ViewCommand.Separator,
                new ViewCommand { Header = "Ne_xt pane", Gesture = "Ctrl+Tab", Execute = () => CyclePane(+1) },
                new ViewCommand { Header = "Pre_vious pane", Gesture = "Ctrl+Shift+Tab", Execute = () => CyclePane(-1) },
                new ViewCommand { Header = "Close", Gesture = "Escape", Execute = Close },
            };
        }

        IReadOnlyList<ViewCommand> BuildSlotCommands()
        {
            bool HasPattern() => PatternData != null;
            bool Assigned() => SlotAssigned;
            bool TrackParam() => SlotAssigned && machine.GetParameter(patternIndex, Slot) is IParameter p && p.Group.Type == ParameterGroupType.Track
                && TargetMachine() is IMachine m && m.TrackCount > 1;
            return new[]
            {
                new ViewCommand { Header = "_Edit points", Gesture = "Enter", Execute = () => FocusPoints(), CanExecute = Assigned },
                new ViewCommand { Header = "_Assign parameter...", Execute = Assign, CanExecute = HasPattern },
                new ViewCommand { Header = "Choose _track...", Execute = ChooseTrack, CanExecute = TrackParam },
                ViewCommand.Separator,
                new ViewCommand { Header = "E_nabled (plays)", IsChecked = () => Envelope?.EnvelopeEnabled == true, CanExecute = Assigned,
                    Execute = () => EditSlot("enable", e => e.EnvelopeEnabled ^= true, () => Envelope!.EnvelopeEnabled ? "Enabled" : "Off, not played") },
                new ViewCommand { Header = "_Curves", IsChecked = () => Envelope?.EnvelopeCurves == true, CanExecute = Assigned,
                    Execute = () => EditSlot("curves", e => e.EnvelopeCurves ^= true, () => Envelope!.EnvelopeCurves ? "Curves: smooth between points" : "Straight lines between points") },
                new ViewCommand { Header = "_Logarithmic values", IsChecked = () => Envelope?.ConvertToLogarithmic == true, CanExecute = Assigned,
                    Execute = () => EditSlot("logarithmic", e => e.ConvertToLogarithmic ^= true, () => Envelope!.ConvertToLogarithmic ? "Logarithmic values on" : "Logarithmic values off") },
                new ViewCommand { Header = "_Shown in the sequence editor", IsChecked = () => Envelope?.EnvelopeVisible == true, CanExecute = Assigned,
                    Execute = () => EditSlot("show", e => e.EnvelopeVisible ^= true, () => Envelope!.EnvelopeVisible ? "Shown in the sequence editor" : "Hidden in the sequence editor") },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Reset points", CanExecute = Assigned, Execute = ResetPoints },
                new ViewCommand { Header = "_Unassign", CanExecute = Assigned, Execute = Unassign },
                ViewCommand.Separator,
                new ViewCommand { Header = "Unfree_ze all points", Gesture = "Ctrl+Shift+Space", CanExecute = Assigned, Execute = () => { ScreenReader.Announce(points.Editor.SetAllFrozen(false)); QueueRefresh(); } },
                new ViewCommand { Header = "_Freeze all points", CanExecute = Assigned, Execute = () => { ScreenReader.Announce(points.Editor.SetAllFrozen(true)); QueueRefresh(); } },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Undo", Gesture = "Ctrl+Z", Execute = () => ScreenReader.Announce(UndoRedo(true)), CanExecute = () => History.CanUndo },
                new ViewCommand { Header = "_Redo", Gesture = "Ctrl+Y", Execute = () => ScreenReader.Announce(UndoRedo(false)), CanExecute = () => History.CanRedo },
                new ViewCommand { Header = "S_peak slot details", Gesture = "Ctrl+I", Execute = () => ScreenReader.Announce(SlotStatus()) },
            };
        }

        IMachine? TargetMachine() => Envelope is { } e && e.MachineName != "" ? Global.Buzz.Song.Machines.FirstOrDefault(m => m.Name == e.MachineName) : null;

        string SlotStatus()
        {
            if (patternIndex < 0) return "No pattern";
            var env = Envelope!;
            string text = EnvelopeBlockPointSource.DescribeSlot(machine, patternIndex, Slot, false);
            if (env.MachineName == "") return text + ". Enter assigns a parameter.";
            int frozen = env.EnvelopePoints.Count(p => p.Freezed);
            return $"{text}. {(env.EnvelopeEnabled ? "Enabled" : "Off")}, {(env.EnvelopeCurves ? "curves" : "straight lines")}"
                + (env.ConvertToLogarithmic ? ", logarithmic" : "")
                + $", {(env.EnvelopeVisible ? "shown" : "hidden")} in the sequence editor, {env.EnvelopePoints.Count} points"
                + (frozen > 0 ? $", {frozen} frozen" : "") + ".";
        }

        string UndoRedo(bool undo)
        {
            string s = undo ? points.Editor.Undo() : points.Editor.Redo();
            QueueRefresh();
            return s;
        }

        void Assign()
        {
            if (PatternData == null) return;
            var choices = new List<ChooserWindow.Choice>();
            foreach (var mac in Global.Buzz.Song.Machines)
            {
                if (mac == Machine) continue;
                for (int g = 0; g < mac.ParameterGroups.Count; g++)
                {
                    var group = mac.ParameterGroups[g];
                    foreach (var par in group.Parameters)
                    {
                        string kind = group.Type switch { ParameterGroupType.Input => "input", ParameterGroupType.Track => "track", _ => "global" };
                        choices.Add(new ChooserWindow.Choice($"{mac.Name}: {par.Name}", (mac, g, par), kind));
                    }
                }
            }
            var chosen = ChooserWindow.Show(this, $"Assign slot {Slot + 1}", choices, "_Search machines and parameters:");
            if (chosen == null)
            {
                ScreenReader.Announce("Cancelled");
                FocusSelected(slotList);
                return;
            }
            var (machineChosen, groupIndex, parameter) = ((IMachine, int, IParameter))chosen.Value;
            EditSlot("assign", e =>
            {
                e.MachineName = machineChosen.Name;
                e.ParamGroup = groupIndex;
                e.ParamName = parameter.Name;
                e.Track = 0;
                e.EnvelopeVisible = true;
                e.EnvelopeEnabled = true;
                e.EnvelopePoints = new List<EnvelopePoint>();   // UpdateEnvPoints makes the start and end points
            }, () =>
            {
                var env = Envelope!;
                string frozen = env.EnvelopePoints.All(p => p.Freezed) ? " Its points are frozen: Ctrl+Shift+Space unfreezes them." : "";
                return $"Assigned. {EnvelopeBlockPointSource.DescribeSlot(machine, patternIndex, Slot, true)}.{frozen}";
            });
            FocusSelected(slotList);
        }

        void ChooseTrack()
        {
            var mac = TargetMachine();
            if (mac == null) return;
            int count = Math.Min(32, Math.Max(1, mac.TrackCount));
            var choices = Enumerable.Range(0, count).Select(t => new ChooserWindow.Choice($"Track {t}", t, t == Envelope!.Track ? "current" : null)).ToList();
            var chosen = ChooserWindow.Show(this, $"Track for slot {Slot + 1}", choices, "_Search tracks:");
            FocusSelected(slotList);
            if (chosen == null) { ScreenReader.Announce("Cancelled"); return; }
            int track = (int)chosen.Value;
            EditSlot("track", e => e.Track = track, () => $"Track {track}");
        }

        void ResetPoints()
        {
            EditSlot("reset", e =>
            {
                e.EnvelopePoints = new List<EnvelopePoint>();
            }, () => "Reset to two points. " + EnvelopeBlockPointSource.DescribeSlot(machine, patternIndex, Slot, true));
        }

        void Unassign()
        {
            EditSlot("unassign", e =>
            {
                e.MachineName = "";
                e.ParamName = "";
                e.ParamGroup = 0;
                e.Track = 0;
                e.EnvelopeVisible = false;
                e.EnvelopePoints = new List<EnvelopePoint>();
            }, () => $"Slot {Slot + 1} unassigned. Ctrl+Z undoes.");
        }

        void SetAllVisible(bool visible)
        {
            EditPattern(visible ? "show all" : "hide all", () =>
            {
                foreach (var e in PatternData!.Envelopes)
                    if (e.MachineName != "") e.EnvelopeVisible = visible;
            }, () => visible ? "All envelopes shown in the sequence editor" : "All envelopes hidden in the sequence editor");
        }

        void CopyFrom(bool all)
        {
            var current = CurrentPattern;
            var choices = Machine.Patterns.Where(p => p != current).Select(p => new ChooserWindow.Choice(p.Name, p, PatternText(p))).ToList();
            var chosen = ChooserWindow.Show(this, all ? "Copy all envelopes from" : "Copy assignments from", choices, "_Search patterns:");
            FocusSelected(patternList);
            if (chosen == null) { ScreenReader.Announce("Cancelled"); return; }
            int from = machine.GetPatternIndexOrCreate((IPattern)chosen.Value);
            if (from < 0) return;
            EditPattern(all ? "copy all" : "copy assignments", () =>
            {
                lock (EnvelopeBlockMachine.syncLock)
                {
                    if (all) machine.CopyAll(from, patternIndex);
                    else machine.CopyAssignments(from, patternIndex);
                }
            }, () => (all ? "Copied envelopes from " : "Copied assignments from ") + ((IPattern)chosen.Value).Name);
        }

        // ------------------------------------------------------------------ keys and focus

        void FocusPoints()
        {
            if (!SlotAssigned)
            {
                ScreenReader.Announce($"Slot {Slot + 1} is not assigned. Enter assigns a parameter.");
                return;
            }
            points.Focus();
            Keyboard.Focus(points);
        }

        static void FocusSelected(ListBox list)
        {
            if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
            list.UpdateLayout();
            if (list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) is ListBoxItem item)
                item.Focus();
            else
                list.Focus();
        }

        int CurrentPane()
        {
            if (points.IsKeyboardFocusWithin) return 2;
            if (slotList.IsKeyboardFocusWithin) return 1;
            return patternList.IsKeyboardFocusWithin ? 0 : -1;
        }

        void FocusPane(int pane)
        {
            switch (pane)
            {
                case 0: FocusSelected(patternList); break;
                case 1: FocusSelected(slotList); break;
                default: points.Focus(); Keyboard.Focus(points); break;
            }
        }

        void CyclePane(int direction)
        {
            int pane = CurrentPane();
            if (pane < 0) pane = direction > 0 ? -1 : 3;
            FocusPane(((pane + direction) % 3 + 3) % 3);
        }

        void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            if (e.Key == Key.Tab && (mods == ModifierKeys.Control || mods == (ModifierKeys.Control | ModifierKeys.Shift)))
            {
                CyclePane(mods.HasFlag(ModifierKeys.Shift) ? -1 : +1);
                e.Handled = true;
                return;
            }
            if (points.IsKeyboardFocusWithin)
                return;   // the points editor has its own keys (undo included)

            if (mods == ModifierKeys.Control && (e.Key == Key.Z || e.Key == Key.Y) || mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z)
            {
                ScreenReader.Announce(UndoRedo(e.Key == Key.Z && mods == ModifierKeys.Control));
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && mods == ModifierKeys.None && !(Keyboard.FocusedElement is MenuItem))
            {
                Close();
                e.Handled = true;
            }
        }

        void PatternList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                FocusSelected(slotList);
                e.Handled = true;
            }
            else if (e.Key == Key.I && Keyboard.Modifiers == ModifierKeys.Control)
            {
                ScreenReader.Announce(CurrentPattern is IPattern p ? "Pattern " + PatternText(p) : "No patterns. Make one in the sequence editor.");
                e.Handled = true;
            }
        }

        void SlotList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            if (e.Key == Key.Enter && mods == ModifierKeys.None)
            {
                if (SlotAssigned) FocusPoints(); else Assign();
                e.Handled = true;
            }
            else if (e.Key == Key.I && mods == ModifierKeys.Control)
            {
                ScreenReader.Announce(SlotStatus());
                e.Handled = true;
            }
            else if (e.Key == Key.Space && mods == (ModifierKeys.Control | ModifierKeys.Shift) && SlotAssigned)
            {
                ScreenReader.Announce(points.Editor.SetAllFrozen(false));
                QueueRefresh();
                e.Handled = true;
            }
        }
    }
}
