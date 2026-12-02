using BuzzGUI.Common;
using BuzzGUI.Common.Accessibility;
using BuzzGUI.Interfaces;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WDE.AudioBlock
{
    /// <summary>
    /// The keyboard and screen reader editor of Audio Block's volume and pan envelopes. Three panes, switched
    /// with Ctrl+Tab: Patterns (the machine's patterns and the audio in each), Envelopes (volume, pan) and
    /// Points (the shared <see cref="EnvelopeEditorElement"/>). Every action is in the menu bar and in each
    /// pane's context menu, with its key. Changes show at once in the machine window and the sequence editor,
    /// and mouse changes there show up here. Ctrl+Z / Ctrl+Y undo and redo edits made in this window.
    ///
    /// Opened by Enter on an Audio Block pattern in the sequence editor, by "Edit Envelopes" in its menu, and by
    /// the "Edit envelopes..." button in the machine's window.
    /// </summary>
    sealed class AudioBlockEnvelopeWindow : Window
    {
        static readonly Dictionary<AudioBlock, AudioBlockEnvelopeWindow> openWindows = new();

        readonly AudioBlock machine;
        readonly ListBox patternList = new() { MinWidth = 200 };
        readonly ListBox envelopeList = new() { MinWidth = 260 };
        readonly ListBoxItem volumeItem = new(), panItem = new();
        readonly EnvelopeEditorElement points;
        readonly Menu menuBar = new();
        readonly IReadOnlyList<ViewCommand> patternCommands, envelopeCommands;

        int blockIndex = -1;       // index into MachineState.AudioBlockInfoTable, -1: no audio in the pattern
        bool refreshQueued;
        bool rebuildingPatterns;

        EditHistory History => machine.AccessibleHistory;
        IMachine Machine => machine.host.Machine;
        IPattern? CurrentPattern => (patternList.SelectedItem as ListBoxItem)?.Tag as IPattern;
        AudioBlock.AudioBlockInfo? Info => blockIndex >= 0 ? machine.MachineState.AudioBlockInfoTable[blockIndex] : null;
        bool IsPan => envelopeList.SelectedIndex == 1;
        bool HasAudio => blockIndex >= 0 && machine.GetSampleLengthInSecondsWithOffset(blockIndex) > 0;

        /// <summary>Opens (or brings to front) the editor of <paramref name="machine"/>, showing <paramref name="pattern"/>.</summary>
        public static void Open(AudioBlock machine, IPattern? pattern)
        {
            if (!openWindows.TryGetValue(machine, out var w))
            {
                w = new AudioBlockEnvelopeWindow(machine);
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
            w.Dispatcher.BeginInvoke(new Action(() => FocusSelected(w.envelopeList)), DispatcherPriority.Input);
        }

        AudioBlockEnvelopeWindow(AudioBlock machine)
        {
            this.machine = machine;
            Width = 960;
            Height = 440;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            if (Application.Current?.MainWindow is Window main && main != this && main.IsVisible)
                Owner = main;

            points = new EnvelopeEditorElement(History) { Margin = new Thickness(4) };
            points.LeaveRequested += () => FocusSelected(envelopeList);
            points.Edited += QueueRefresh;

            patternCommands = BuildPatternCommands();
            envelopeCommands = BuildEnvelopeCommands();

            // ---- layout
            var root = new DockPanel();
            DockPanel.SetDock(menuBar, Dock.Top);
            root.Children.Add(menuBar);
            AddMenu("_Pattern", () => patternCommands);
            AddMenu("_Envelope", () => envelopeCommands);
            AddMenu("P_oint", () => points.Commands);

            var grid = new Grid { Margin = new Thickness(6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(Pane("P_atterns", patternList, 0));
            grid.Children.Add(Pane("En_velopes", envelopeList, 1));
            grid.Children.Add(Pane("Poi_nts", points, 2));
            root.Children.Add(grid);
            Content = root;

            AutomationProperties.SetName(patternList, "Patterns");
            AutomationProperties.SetHelpText(patternList, "Patterns of this Audio Block and their audio. Enter goes to the envelopes. Ctrl+Tab switches panes.");
            AutomationProperties.SetName(envelopeList, "Envelopes");
            AutomationProperties.SetHelpText(envelopeList, "Volume and pan envelope of the pattern's audio. Enter edits the points. Applications key for envelope commands.");
            patternList.ContextMenu = ViewCommand.MakeContextMenu(patternCommands);
            envelopeList.ContextMenu = ViewCommand.MakeContextMenu(envelopeCommands);

            envelopeList.Items.Add(volumeItem);
            envelopeList.Items.Add(panItem);
            envelopeList.SelectedIndex = 0;

            patternList.SelectionChanged += (s, e) =>
            {
                if (rebuildingPatterns) return;
                SelectPattern(CurrentPattern);
            };
            envelopeList.SelectionChanged += (s, e) => UpdateEditorSource();

            KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.None);   // Ctrl+Tab is ours (panes)
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
            PreviewKeyDown += Window_PreviewKeyDown;
            patternList.PreviewKeyDown += PatternList_PreviewKeyDown;
            envelopeList.PreviewKeyDown += EnvelopeList_PreviewKeyDown;

            // ---- follow changes made elsewhere (mouse edits, waves, offsets, renamed patterns, tempo)
            machine.PropertyChanged += Machine_PropertyChanged;
            machine.UpdateWaveGraph += Machine_UpdateWaveGraph;
            Machine.PatternAdded += Machine_PatternsChanged;
            Machine.PatternRemoved += Machine_PatternsChanged;
            Machine.PropertyChanged += HostMachine_PropertyChanged;
            Global.Buzz.PropertyChanged += Buzz_PropertyChanged;
            AudioBlock.Settings.PropertyChanged += Settings_PropertyChanged;
            Closed += (s, e) =>
            {
                machine.PropertyChanged -= Machine_PropertyChanged;
                machine.UpdateWaveGraph -= Machine_UpdateWaveGraph;
                Machine.PatternAdded -= Machine_PatternsChanged;
                Machine.PatternRemoved -= Machine_PatternsChanged;
                Machine.PropertyChanged -= HostMachine_PropertyChanged;
                Global.Buzz.PropertyChanged -= Buzz_PropertyChanged;
                AudioBlock.Settings.PropertyChanged -= Settings_PropertyChanged;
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

        int BlockOf(IPattern p) => string.IsNullOrEmpty(p.Name) ? -1 : machine.GetTableIndexFromPatternName(p.Name);

        string WaveName(int block)
        {
            int w = machine.MachineState.AudioBlockInfoTable[block].WavetableIndex;
            var waves = Global.Buzz.Song.Wavetable.Waves;
            return w >= 0 && w < waves.Count && waves[w] != null ? waves[w].Name : "";
        }

        /// <summary>"Audio 00, kick, 2.5 seconds" / "00, no audio".</summary>
        string PatternText(IPattern p)
        {
            int block = BlockOf(p);
            if (block < 0) return $"{p.Name}, no audio";
            string wave = WaveName(block);
            if (wave == "") return $"{p.Name}, no wave";
            double length = machine.GetSampleLengthInSecondsWithOffset(block);
            return $"{p.Name}, {wave}, {EnvelopePointEditor.Number(length, 2)} seconds";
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
            SelectPattern(CurrentPattern);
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

        void SelectPattern(IPattern? pattern)
        {
            blockIndex = pattern == null ? -1 : BlockOf(pattern);
            if (HasAudio)
            {
                // Envelopes are made when first drawn; make them now if they were never shown.
                var info = Info!;
                if (info.VolumeEnvelopePoints.Count < 2 || info.PanEnvelopePoints.Count < 2)
                {
                    lock (AudioBlock.syncLock)
                        machine.UpdateEnvData(blockIndex);
                    machine.AccessibleEnvelopesChanged(blockIndex, modified: false);
                }
            }
            Title = pattern == null ? $"Envelopes - {Machine.Name} - no patterns" : $"Envelopes - {Machine.Name} - pattern {pattern.Name}";
            UpdateEnvelopeTexts();
            UpdateEditorSource();
        }

        // ------------------------------------------------------------------ envelopes

        string EnvelopeText(bool pan)
        {
            if (blockIndex < 0) return (pan ? "Pan" : "Volume") + ", no audio in this pattern";
            var info = Info!;
            bool enabled = pan ? info.PanEnvelopeEnabled : info.VolumeEnvelopeEnabled;
            bool curves = pan ? info.PanEnvelopeCurves : info.VolumeEnvelopeCurves;
            int n = pan ? info.PanEnvelopePoints.Count : info.VolumeEnvelopePoints.Count;
            string text = (pan ? "Pan" : "Volume") + (enabled ? ", on" : ", off");
            text += n == 1 ? ", 1 point" : $", {n} points";
            if (curves) text += ", curves";
            if (!pan && info.VolumeEnvelopeMode == 1) text += ", up to +6 dB";
            return text;
        }

        void UpdateEnvelopeTexts()
        {
            foreach (var (item, pan) in new[] { (volumeItem, false), (panItem, true) })
            {
                string text = EnvelopeText(pan);
                if (!Equals(item.Content, text))
                {
                    item.Content = text;
                    AutomationProperties.SetName(item, text);
                }
            }
        }

        void UpdateEditorSource()
        {
            var current = points.Source as OffNotingSource;
            if (current != null && current.Inner.BlockIndex == blockIndex && current.Inner.IsPan == IsPan)
            {
                points.Refresh();
                return;
            }
            points.Source = blockIndex < 0 ? null : new OffNotingSource(new AudioBlockPointSource(machine, blockIndex, IsPan), this);
        }

        /// <summary>The point source, with ", off" in its title while the envelope doesn't play.</summary>
        sealed class OffNotingSource : IEnvelopePointSource
        {
            readonly AudioBlockEnvelopeWindow window;
            public OffNotingSource(AudioBlockPointSource inner, AudioBlockEnvelopeWindow window) { Inner = inner; this.window = window; }
            public AudioBlockPointSource Inner { get; }
            bool Off => window.Info is { } i && !(Inner.IsPan ? i.PanEnvelopeEnabled : i.VolumeEnvelopeEnabled);
            public string Title => Inner.Title + (Off ? ", off (Ctrl+E in the envelope list turns it on)" : "");
            public bool IsAvailable => Inner.IsAvailable;
            public string UnavailableText => Inner.UnavailableText;
            public IReadOnlyList<EnvelopePointData> GetPoints() => Inner.GetPoints();
            public void SetPoints(IReadOnlyList<EnvelopePointData> points) => Inner.SetPoints(points);
            public string DescribeTime(double time) => Inner.DescribeTime(time);
            public string DescribeTimeExact(double time) => Inner.DescribeTimeExact(time);
            public string DescribeValue(double value) => Inner.DescribeValue(value);
            public string FormatTimeForEdit(double time) => Inner.FormatTimeForEdit(time);
            public bool TryParseTime(string text, out double time) => Inner.TryParseTime(text, out time);
            public string TimeEditLabel => Inner.TimeEditLabel;
            public string FormatValueForEdit(double value) => Inner.FormatValueForEdit(value);
            public bool TryParseValue(string text, out double value) => Inner.TryParseValue(text, out value);
            public string ValueEditLabel => Inner.ValueEditLabel;
            public double SmallTimeStep => Inner.SmallTimeStep;
            public double LargeTimeStep => Inner.LargeTimeStep;
            public string SmallStepName => Inner.SmallStepName;
            public string LargeStepName => Inner.LargeStepName;
            public double ValueStep(EnvelopeValueStep step) => Inner.ValueStep(step);
            public double? NextValue(double value, int direction, EnvelopeValueStep step) => Inner.NextValue(value, direction, step);
            public double QuantizeValue(double value) => Inner.QuantizeValue(value);
            public string PointNote(int index) => Inner.PointNote(index);
        }

        // ------------------------------------------------------------------ refreshing after changes

        void QueueRefresh()
        {
            if (refreshQueued) return;
            refreshQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                refreshQueued = false;
                if (CurrentPattern is IPattern p && BlockOf(p) != blockIndex)
                {
                    SelectPattern(p);   // audio assigned to or taken from the pattern
                }
                UpdateEnvelopeTexts();
                foreach (ListBoxItem item in patternList.Items)
                    if (item.Tag is IPattern pat)
                    {
                        string text = PatternText(pat);
                        if (!Equals(item.Content, text)) { item.Content = text; AutomationProperties.SetName(item, text); }
                    }
                points.Refresh();
            }), DispatcherPriority.Background);
        }

        void Machine_PropertyChanged(object? sender, PropertyChangedEventArgs e) => QueueRefresh();

        void Machine_UpdateWaveGraph(AudioBlock ab, EventArgs e) => QueueRefresh();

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

        void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AudioBlockSettings.EnvelopeTimeInSeconds))
                QueueRefresh();
        }

        // ------------------------------------------------------------------ undoable envelope edits

        sealed record Snapshot(
            List<AudioBlock.VolumeEnvelopePoint> Volume, List<AudioBlock.PanEnvelopePoint> Pan,
            bool VolumeEnabled, bool PanEnabled, bool VolumeCurves, bool PanCurves,
            bool VolumeVisible, bool PanVisible, int VolumeMode);

        static List<AudioBlock.VolumeEnvelopePoint> Copy(List<AudioBlock.VolumeEnvelopePoint> l) =>
            l.Select(p => new AudioBlock.VolumeEnvelopePoint { TimeStamp = p.TimeStamp, Value = p.Value, Freezed = p.Freezed }).ToList();

        static List<AudioBlock.PanEnvelopePoint> Copy(List<AudioBlock.PanEnvelopePoint> l) =>
            l.Select(p => new AudioBlock.PanEnvelopePoint { TimeStamp = p.TimeStamp, Value = p.Value, Freezed = p.Freezed }).ToList();

        static Snapshot Take(AudioBlock.AudioBlockInfo i) => new(
            Copy(i.VolumeEnvelopePoints), Copy(i.PanEnvelopePoints),
            i.VolumeEnvelopeEnabled, i.PanEnvelopeEnabled, i.VolumeEnvelopeCurves, i.PanEnvelopeCurves,
            i.VolumeEnvelopeVisible, i.PanEnvelopeVisible, i.VolumeEnvelopeMode);

        void Restore(int block, Snapshot s)
        {
            var i = machine.MachineState.AudioBlockInfoTable[block];
            lock (AudioBlock.syncLock)
            {
                i.VolumeEnvelopePoints = Copy(s.Volume);
                i.PanEnvelopePoints = Copy(s.Pan);
                i.VolumeEnvelopeEnabled = s.VolumeEnabled;
                i.PanEnvelopeEnabled = s.PanEnabled;
                i.VolumeEnvelopeCurves = s.VolumeCurves;
                i.PanEnvelopeCurves = s.PanCurves;
                i.VolumeEnvelopeVisible = s.VolumeVisible;
                i.PanEnvelopeVisible = s.PanVisible;
                i.VolumeEnvelopeMode = s.VolumeMode;
                machine.UpdateEnvData(block);
            }
            machine.AccessibleEnvelopesChanged(block);
            QueueRefresh();
        }

        /// <summary>Changes the pattern's envelopes as one undoable edit and speaks <paramref name="spoken"/>.</summary>
        void EditEnvelopes(string description, Action<AudioBlock.AudioBlockInfo> change, Func<string> spoken)
        {
            var info = Info;
            if (info == null) { ScreenReader.Announce("No audio in this pattern"); return; }
            int block = blockIndex;
            var before = Take(info);
            lock (AudioBlock.syncLock)
            {
                change(info);
                machine.UpdateEnvData(block);
            }
            var after = Take(info);
            History.Add(description, () => Restore(block, before), () => Restore(block, after));
            machine.AccessibleEnvelopesChanged(block);
            UpdateEnvelopeTexts();
            UpdateEditorSource();
            points.Refresh();
            ScreenReader.Announce(spoken());
        }

        // ------------------------------------------------------------------ commands

        IReadOnlyList<ViewCommand> BuildPatternCommands()
        {
            return new[]
            {
                new ViewCommand { Header = "_Go to envelopes", Gesture = "Enter", Execute = () => FocusSelected(envelopeList), CanExecute = () => CurrentPattern != null },
                ViewCommand.Separator,
                new ViewCommand { Header = "Speak times in _seconds", IsChecked = () => AudioBlock.Settings.EnvelopeTimeInSeconds, Execute = ToggleSeconds },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Undo", Gesture = "Ctrl+Z", Execute = () => ScreenReader.Announce(UndoRedo(true)), CanExecute = () => History.CanUndo },
                new ViewCommand { Header = "_Redo", Gesture = "Ctrl+Y", Execute = () => ScreenReader.Announce(UndoRedo(false)), CanExecute = () => History.CanRedo },
                ViewCommand.Separator,
                new ViewCommand { Header = "Ne_xt pane", Gesture = "Ctrl+Tab", Execute = () => CyclePane(+1) },
                new ViewCommand { Header = "Pre_vious pane", Gesture = "Ctrl+Shift+Tab", Execute = () => CyclePane(-1) },
                new ViewCommand { Header = "Close", Gesture = "Escape", Execute = Close },
            };
        }

        IReadOnlyList<ViewCommand> BuildEnvelopeCommands()
        {
            bool Has() => HasAudio;
            bool Volume() => HasAudio && !IsPan;
            string Name() => IsPan ? "Pan" : "Volume";
            return new[]
            {
                new ViewCommand { Header = "_Edit points", Gesture = "Enter", Execute = FocusPoints, CanExecute = Has },
                ViewCommand.Separator,
                new ViewCommand { Header = "E_nabled (plays)", Gesture = "Ctrl+E", IsChecked = () => Info is { } i && (IsPan ? i.PanEnvelopeEnabled : i.VolumeEnvelopeEnabled), CanExecute = Has,
                    Execute = () => EditEnvelopes("enable", i => { if (IsPan) i.PanEnvelopeEnabled ^= true; else i.VolumeEnvelopeEnabled ^= true; },
                        () => Name() + ((IsPan ? Info!.PanEnvelopeEnabled : Info!.VolumeEnvelopeEnabled) ? " envelope on" : " envelope off, not played")) },
                new ViewCommand { Header = "_Curves", IsChecked = () => Info is { } i && (IsPan ? i.PanEnvelopeCurves : i.VolumeEnvelopeCurves), CanExecute = Has,
                    Execute = () => EditEnvelopes("curves", i => { if (IsPan) i.PanEnvelopeCurves ^= true; else i.VolumeEnvelopeCurves ^= true; },
                        () => (IsPan ? Info!.PanEnvelopeCurves : Info!.VolumeEnvelopeCurves) ? "Curves: smooth between points" : "Straight lines between points") },
                new ViewCommand { Header = "_Shown in the machine window and sequence editor", IsChecked = () => Info is { } i && (IsPan ? i.PanEnvelopeVisible : i.VolumeEnvelopeVisible), CanExecute = Has,
                    Execute = () => EditEnvelopes("show", i => { if (IsPan) i.PanEnvelopeVisible ^= true; else i.VolumeEnvelopeVisible ^= true; },
                        () => (IsPan ? Info!.PanEnvelopeVisible : Info!.VolumeEnvelopeVisible) ? "Shown" : "Hidden") },
                new ViewCommand { Header = "Volume up to _+6 dB", IsChecked = () => Info?.VolumeEnvelopeMode == 1, CanExecute = Volume,
                    Execute = ToggleSixDb },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Reset points", CanExecute = Has, Execute = ResetPoints },
                new ViewCommand { Header = "Unfree_ze all points", Gesture = "Ctrl+Shift+Space", CanExecute = Has, Execute = () => { ScreenReader.Announce(points.Editor.SetAllFrozen(false)); QueueRefresh(); } },
                new ViewCommand { Header = "_Freeze all points", CanExecute = Has, Execute = () => { ScreenReader.Announce(points.Editor.SetAllFrozen(true)); QueueRefresh(); } },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Undo", Gesture = "Ctrl+Z", Execute = () => ScreenReader.Announce(UndoRedo(true)), CanExecute = () => History.CanUndo },
                new ViewCommand { Header = "_Redo", Gesture = "Ctrl+Y", Execute = () => ScreenReader.Announce(UndoRedo(false)), CanExecute = () => History.CanRedo },
                new ViewCommand { Header = "S_peak envelope details", Gesture = "Ctrl+I", Execute = () => ScreenReader.Announce(EnvelopeStatus()) },
            };
        }

        void ToggleSeconds()
        {
            bool seconds = !AudioBlock.Settings.EnvelopeTimeInSeconds;
            AudioBlock.Settings.Set(nameof(AudioBlockSettings.EnvelopeTimeInSeconds), seconds);
            AudioBlock.Settings.Save();
            points.Refresh();
            ScreenReader.Announce(seconds ? "Times in seconds" : "Times in beats and ticks");
        }

        void ToggleSixDb()
        {
            EditEnvelopes("volume range", i =>
            {
                i.VolumeEnvelopeMode = i.VolumeEnvelopeMode == 1 ? 0 : 1;
                if (i.VolumeEnvelopeMode == 0)
                {
                    // Down to 0 dB: louder points come down to 0 dB, as with the mouse menu.
                    i.VolumeEnvelopePoints = Copy(i.VolumeEnvelopePoints);
                    foreach (var p in i.VolumeEnvelopePoints)
                        p.Value = Math.Min(p.Value, EnvelopeLayerVolume.ENVELOPE_MODE_0DB_MAX);
                }
            }, () => Info!.VolumeEnvelopeMode == 1 ? "Volume up to +6 dB" : "Volume up to 0 dB");
        }

        void ResetPoints()
        {
            EditEnvelopes("reset", i =>
            {
                if (IsPan) i.PanEnvelopePoints = new List<AudioBlock.PanEnvelopePoint>();
                else i.VolumeEnvelopePoints = new List<AudioBlock.VolumeEnvelopePoint>();
                // UpdateEnvData (in EditEnvelopes) makes the two default points.
            }, () => "Reset to two points. " + EnvelopeText(IsPan));
        }

        string EnvelopeStatus()
        {
            if (CurrentPattern is not IPattern p) return "No patterns";
            if (blockIndex < 0) return $"Pattern {p.Name} has no audio. Choose a wave for it in the machine's window.";
            var info = Info!;
            int frozen = IsPan ? info.PanEnvelopePoints.Count(x => x.Freezed) : info.VolumeEnvelopePoints.Count(x => x.Freezed);
            bool visible = IsPan ? info.PanEnvelopeVisible : info.VolumeEnvelopeVisible;
            return $"Pattern {PatternText(p)}. {EnvelopeText(IsPan)}, {(visible ? "shown" : "hidden")}"
                + (frozen > 0 ? $", {frozen} frozen" : "") + ".";
        }

        string UndoRedo(bool undo)
        {
            string s = undo ? points.Editor.Undo() : points.Editor.Redo();
            QueueRefresh();
            return s;
        }

        // ------------------------------------------------------------------ keys and focus

        void FocusPoints()
        {
            if (!HasAudio)
            {
                ScreenReader.Announce(blockIndex < 0 ? "No audio in this pattern. Choose a wave for it in the machine's window." : "This pattern's audio has no wave.");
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
            if (envelopeList.IsKeyboardFocusWithin) return 1;
            return patternList.IsKeyboardFocusWithin ? 0 : -1;
        }

        void FocusPane(int pane)
        {
            switch (pane)
            {
                case 0: FocusSelected(patternList); break;
                case 1: FocusSelected(envelopeList); break;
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
                FocusSelected(envelopeList);
                e.Handled = true;
            }
            else if (e.Key == Key.I && Keyboard.Modifiers == ModifierKeys.Control)
            {
                ScreenReader.Announce(CurrentPattern is IPattern p ? "Pattern " + PatternText(p) : "No patterns. Make one in the sequence editor or the machine's window.");
                e.Handled = true;
            }
        }

        void EnvelopeList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            ViewCommand? c = null;
            if (e.Key == Key.Enter && mods == ModifierKeys.None) c = envelopeCommands.First(x => x.Gesture == "Enter");
            else if (e.Key == Key.I && mods == ModifierKeys.Control) c = envelopeCommands.First(x => x.Gesture == "Ctrl+I");
            else if (e.Key == Key.E && mods == ModifierKeys.Control) c = envelopeCommands.First(x => x.Gesture == "Ctrl+E");
            else if (e.Key == Key.Space && mods == (ModifierKeys.Control | ModifierKeys.Shift)) c = envelopeCommands.First(x => x.Gesture == "Ctrl+Shift+Space");
            if (c == null) return;
            if (c.CanExecute()) c.Execute();
            else if (!HasAudio) ScreenReader.Announce("No audio in this pattern. Choose a wave for it in the machine's window.");
            e.Handled = true;
        }
    }
}
