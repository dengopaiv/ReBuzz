using BuzzGUI.Common;
using BuzzGUI.Common.Accessibility;
using BuzzGUI.EnvelopeControl;
using BuzzGUI.FileBrowser;
using BuzzGUI.Interfaces;
using BuzzGUI.WaveformControl;
using BuzzGUI.WavetableView;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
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
    /// Screen reader support for the wavetable view.
    ///
    /// The view itself is theme XAML (RunTime/Themes/*/WavetableView) without code-behind, so this class
    /// finds its parts after loading and fixes them up, whatever the theme:
    ///   - names for the lists, the "&lt;&lt;" / "&gt;&gt;" buttons and the unlabelled sliders and combo boxes,
    ///     volume sliders that speak decibels, layer buttons that do nothing disabled;
    ///   - panes: Waves, Files, Layers, Editor (BuzzGUI.WaveformControl.WaveformEditorAccessibility), Parameters, Envelope
    ///     (the keyboard editor of BuzzGUI.EnvelopeControl, inside the Parameters tab). Ctrl+Tab / Ctrl+Shift+Tab move between them, Escape returns to Waves;
    ///   - keys in the wave list: Space plays, Shift+Space stops, Delete clears, Ctrl+C / Ctrl+V copy and paste, Enter goes to the files;
    ///   - keys in the file list (BuzzGUI.FileBrowser / WavetableVM): Enter loads the file into the selected wave or opens a folder,
    ///     Left goes up, Space plays the file;
    ///   - Ctrl+L or Alt+D (as in Explorer) types a folder path for the file list;
    ///   - the same commands in the Wave menu of the menu bar and in the context menus (Applications key).
    /// </summary>
    internal sealed class AccessibleWavetable
    {
        enum Pane { Waves, Files, Layers, Editor, Parameters, Envelope }

        readonly UserControl view;
        readonly WavetableVM vm;

        ListView waves;
        FileBrowser fileBrowser;
        DataGrid layerGrid;
        TabControl tabs;
        TabItem parametersTab;
        TabItem editorTab;
        WaveformControl waveformControl;
        EnvelopeControl envelopeControl;
        CheckBox envelopeEnabledBox;
        Panel slotButtons;
        Panel layerButtons;
        Control firstParameter;
        bool ready;

        /// <summary>Wave menu: every wavetable action with its key.</summary>
        public IReadOnlyList<ViewCommand> Commands { get; }

        readonly LazyEditorCommands editorCommands;

        /// <summary>A command list that is filled in later (the Wave menu is built before the view is loaded).</summary>
        sealed class LazyEditorCommands : IReadOnlyList<ViewCommand>
        {
            readonly Func<IReadOnlyList<ViewCommand>> source;
            public LazyEditorCommands(Func<IReadOnlyList<ViewCommand>> source) { this.source = source; }
            IReadOnlyList<ViewCommand> List => source() ?? Array.Empty<ViewCommand>();
            public ViewCommand this[int index] => List[index];
            public int Count => List.Count;
            public IEnumerator<ViewCommand> GetEnumerator() => List.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        readonly ViewCommand loadCommand, pathCommand, playCommand, stopCommand, copyCommand, pasteCommand, clearCommand;
        readonly IReadOnlyList<ViewCommand> waveListCommands;
        readonly IReadOnlyList<ViewCommand> fileListCommands;

        public AccessibleWavetable(UserControl view, WavetableVM vm)
        {
            this.view = view;
            this.vm = vm;

            Func<bool> hasWave = () => SelectedSlot?.HasWave == true;

            loadCommand = new ViewCommand
            {
                Header = "_Load selected file into wave",
                Gesture = "Enter in files",
                Execute = LoadSelectedFile,
                CanExecute = () => SelectedSlot != null
            };
            pathCommand = new ViewCommand
            {
                Header = "Type folder pat_h...",
                Gesture = "Ctrl+L",
                Key = Key.L,
                Modifiers = ModifierKeys.Control,
                Execute = () => fileBrowser?.EditPath(),
                CanExecute = () => fileBrowser != null
            };
            playCommand = new ViewCommand { Header = "_Play wave", Gesture = "Space", Execute = () => Run(s => s.PlayCommand), CanExecute = hasWave };
            stopCommand = new ViewCommand { Header = "S_top wave", Gesture = "Shift+Space", Execute = () => Run(s => s.StopCommand), CanExecute = hasWave };
            copyCommand = new ViewCommand { Header = "_Copy wave", Gesture = "Ctrl+C", Execute = () => Run(s => s.CopyCommand), CanExecute = hasWave };
            pasteCommand = new ViewCommand { Header = "P_aste wave", Gesture = "Ctrl+V", Execute = () => Run(s => s.PasteCommand), CanExecute = () => SelectedSlot?.PasteCommand.CanExecute(null) == true };
            clearCommand = new ViewCommand { Header = "Cl_ear wave", Gesture = "Delete", Execute = () => Run(s => s.ClearCommand), CanExecute = hasWave };
            var saveCommand = new ViewCommand { Header = "_Save wave to file...", Execute = () => Run(s => s.SaveCommand), CanExecute = hasWave };
            var describeCommand = new ViewCommand { Header = "_Describe wave", Execute = () => ScreenReader.Announce(DescribeSelectedWave()) };

            var playFileCommand = new ViewCommand
            {
                Header = "Play selected _file",
                Gesture = "Space",
                Execute = () => { var f = SelectedFile; if (f != null) vm.PlayFileCommand.Execute(f); },
                CanExecute = () => SelectedFile != null
            };
            var upCommand = new ViewCommand { Header = "Go _up a folder", Gesture = "Left", Execute = () => { FocusPane(Pane.Files, false); fileBrowser?.NavigateToParent(); }, CanExecute = () => fileBrowser != null };
            var searchCommand = new ViewCommand { Header = "Search _in files", Gesture = "Ctrl+F", Execute = FocusSearchBox, CanExecute = () => fileBrowser != null };

            // The theme XAML is already parsed, so the waveform editor (inside the Editor tab) exists now.
            waveformControl = LogicalDescendants(view).OfType<WaveformControl>().FirstOrDefault();
            if (waveformControl?.Editor != null)
                waveformControl.Editor.LeaveRequested += () => FocusPane(Pane.Waves, false);

            // The waveform editor's own commands for the Wave menu.
            editorCommands = new LazyEditorCommands(() => waveformControl?.Editor?.Commands);

            // The wave envelope (Parameters tab): keyboard editor, named after the wave and the envelope.
            envelopeControl = LogicalDescendants(view).OfType<EnvelopeControl>().FirstOrDefault();
            if (envelopeControl != null)
            {
                envelopeControl.KeyboardEditor.LeaveRequested += () => FocusPane(Pane.Waves, false);
                envelopeControl.EnvelopeTitle = () =>
                {
                    var slot = SelectedSlot;
                    string name = slot?.SelectedEnvelope?.Name;
                    bool off = envelopeControl.Envelope?.IsEnabled == false;
                    return $"Wave {slot?.NumberString}, {(string.IsNullOrEmpty(name) ? "" : name + " ")}envelope{(off ? ", off" : "")}";
                };
            }
            var envelopeCommands = new LazyEditorCommands(() => envelopeControl?.KeyboardEditor.Commands);

            var paneCommands = new[]
            {
                new ViewCommand { Header = "Go to _waves", Gesture = "Escape", Execute = () => FocusPane(Pane.Waves, true) },
                new ViewCommand { Header = "Go to file_s", Execute = () => FocusPane(Pane.Files, true) },
                new ViewCommand { Header = "Go to la_yers", Execute = () => FocusPane(Pane.Layers, true) },
                new ViewCommand { Header = "Go to waveform _editor", Execute = () => FocusPane(Pane.Editor, true) },
                new ViewCommand { Header = "Go to wave pa_rameters", Execute = () => FocusPane(Pane.Parameters, true) },
                new ViewCommand { Header = "Go to wave en_velope", Execute = () => FocusPane(Pane.Envelope, true) },
                new ViewCommand { Header = "Ne_xt pane", Gesture = "Ctrl+Tab", Execute = () => CyclePane(+1) },
                new ViewCommand { Header = "Pre_vious pane", Gesture = "Ctrl+Shift+Tab", Execute = () => CyclePane(-1) },
            };

            Commands = new List<ViewCommand>
            {
                loadCommand, playCommand, stopCommand, saveCommand, ViewCommand.Separator,
                copyCommand, pasteCommand, clearCommand, ViewCommand.Separator,
                describeCommand, ViewCommand.Separator,
                playFileCommand, upCommand, pathCommand, searchCommand, ViewCommand.Separator,
            }.Concat(paneCommands)
             .Concat(new[] { ViewCommand.Separator, new ViewCommand { Header = "Wave_form editor", Children = editorCommands },
                             new ViewCommand { Header = "Wave envelope", Children = envelopeCommands } })
             .ToList();

            waveListCommands = new List<ViewCommand>
            {
                new ViewCommand { Header = "_Choose file to load", Gesture = "Enter", Execute = () => FocusPane(Pane.Files, true) },
                playCommand, stopCommand, saveCommand, ViewCommand.Separator,
                copyCommand, pasteCommand, clearCommand, ViewCommand.Separator,
                describeCommand,
            };

            fileListCommands = new List<ViewCommand>
            {
                new ViewCommand
                {
                    Header = "_Load into selected wave",
                    Gesture = "Enter",
                    Execute = LoadSelectedFile,
                    CanExecute = () => SelectedFile?.IsFile == true
                },
                playFileCommand, upCommand, pathCommand, searchCommand,
            };

            if (view.IsLoaded)
                Setup();
            else
                view.Loaded += (s, e) => Setup();
        }

        // ------------------------------------------------------------------ state

        WaveSlotVM SelectedSlot
        {
            get
            {
                if (vm.SelectedItem != null) return vm.SelectedItem;
                var list = vm.Waves;
                if (list == null || list.Count == 0) return null;
                return list[Math.Max(0, Math.Min(vm.SelectedWaveIndex, list.Count - 1))];
            }
        }

        FSItemVM SelectedFile => fileBrowser?.ListView.SelectedItem as FSItemVM;

        void Run(Func<WaveSlotVM, ICommand> command)
        {
            var slot = SelectedSlot;
            if (slot == null) return;
            var c = command(slot);
            if (c.CanExecute(null))
                c.Execute(null);
        }

        void LoadSelectedFile()
        {
            if (fileBrowser == null) return;
            var files = fileBrowser.ListView.SelectedItems.Cast<object>().Where(o => o is FSItemVM f && f.IsFile).ToList();
            if (files.Count == 0)
            {
                ScreenReader.Announce("No file selected. Choose a file in the file list first.");
                return;
            }
            vm.LoadIntoSelectedWave(files);
        }

        /// <summary>Undo / redo without losing the place in the waveform editor.</summary>
        public void KeepEditorPosition(Action action)
        {
            if (waveformControl?.Editor != null)
                waveformControl.Editor.KeepPosition(action);
            else
                action();
        }

        public string DescribeSelectedWave() => SelectedSlot?.Describe() ?? "No wave selected.";

        // ------------------------------------------------------------------ setup

        void Setup()
        {
            if (ready) return;
            ready = true;

            waves = Find<ListView>("waves");
            fileBrowser = Find<FileBrowser>("fileBrowser");
            layerGrid = Find<DataGrid>("layerGrid");
            tabs = LogicalDescendants(view).OfType<TabControl>().FirstOrDefault();
            parametersTab = tabs?.Items.OfType<TabItem>().FirstOrDefault(t => (t.Header as string) == "Parameters");
            editorTab = tabs?.Items.OfType<TabItem>().FirstOrDefault(t => (t.Header as string) == "Editor");

            KeyboardNavigation.SetTabNavigation(view, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetControlTabNavigation(view, KeyboardNavigationMode.None);   // Ctrl+Tab is ours (panes)
            view.PreviewKeyDown += View_PreviewKeyDown;

            if (waves != null)
            {
                AutomationProperties.SetName(waves, "Waves");
                AutomationProperties.SetHelpText(waves, "Enter chooses a file to load, Space plays, Delete clears, Applications key for more.");
                waves.PreviewKeyDown += Waves_PreviewKeyDown;
                waves.ContextMenu = AccessibleMachineView.MakeContextMenu(waveListCommands);
            }

            if (fileBrowser != null)
            {
                AutomationProperties.SetHelpText(fileBrowser.ListView,
                    "Enter opens a folder or loads the file into the selected wave, Left goes up a folder, Space plays the file, Escape returns to the waves.");
                fileBrowser.ListView.ContextMenu = AccessibleMachineView.MakeContextMenu(fileListCommands);
            }

            if (layerGrid != null)
            {
                AutomationProperties.SetName(layerGrid, "Layers");
                NameLayerCells();
            }

            foreach (var splitter in LogicalDescendants(view).OfType<GridSplitter>())
            {
                AutomationProperties.SetName(splitter, double.IsNaN(splitter.Height)
                    ? "Divider between files and metadata"
                    : "Divider between wave list and layers");
            }

            if (tabs != null)
                AutomationProperties.SetName(tabs, "Wave editor and parameters");

            NameButtons();
            NameParameterControls();
        }

        T Find<T>(string name) where T : class =>
            view.FindName(name) as T ?? LogicalDescendants(view).OfType<FrameworkElement>().FirstOrDefault(e => e.Name == name) as T;

        static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var d in LogicalDescendants(child))
                    yield return d;
            }
        }

        static string BindingPath(DependencyObject d, DependencyProperty p) =>
            BindingOperations.GetBinding(d, p)?.Path?.Path ?? "";

        /// <summary>Cells say their column: "Loop end 11025" instead of "11025".</summary>
        void NameLayerCells()
        {
            var cellNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Root"] = nameof(WaveLayerVM.RootNoteCellName),
                ["Length"] = nameof(WaveLayerVM.SampleCountCellName),
                ["Rate"] = nameof(WaveLayerVM.SampleRateCellName),
                ["Loop Start"] = nameof(WaveLayerVM.LoopStartCellName),
                ["Loop End"] = nameof(WaveLayerVM.LoopEndCellName),
            };

            foreach (var column in layerGrid.Columns)
            {
                if (column.Header is not string header || !cellNames.TryGetValue(header, out var property))
                    continue;
                var style = new Style(typeof(DataGridCell), column.CellStyle ?? layerGrid.CellStyle);
                style.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding(property)));
                column.CellStyle = style;
            }
        }

        void NameButtons()
        {
            var names = new Dictionary<string, (string Name, string Key)>
            {
                ["LoadCommand"] = ("Load selected file into wave", ""),
                ["SaveCommand"] = ("Save wave to file", ""),
                ["PlayCommand"] = ("Play wave", "Space"),
                ["StopCommand"] = ("Stop wave", "Shift+Space"),
                ["CopyCommand"] = ("Copy wave", "Ctrl+C"),
                ["PasteCommand"] = ("Paste wave", "Ctrl+V"),
                ["ClearCommand"] = ("Clear wave", "Delete"),
                ["LoadLayerCommand"] = ("Add selected file as a layer", ""),
                ["SaveLayerCommand"] = ("Save layer to file", ""),
                ["PlayLayerCommand"] = ("Play layer", ""),
                ["StopLayerCommand"] = ("Stop layer", ""),
                ["CopyLayerCommand"] = ("Copy layer", ""),
                ["PasteLayerCommand"] = ("Paste layer", ""),
                ["AddLayerCommand"] = ("Add layer", ""),
                ["ClearLayerCommand"] = ("Clear layer", ""),
            };
            // ReBuzz has not implemented these yet: they only write to the debug console.
            var notImplemented = new HashSet<string> { "PlayLayerCommand", "StopLayerCommand", "AddLayerCommand" };

            foreach (var b in LogicalDescendants(view).OfType<Button>().ToList())
            {
                var path = BindingPath(b, ButtonBase.CommandProperty);
                if (!names.TryGetValue(path, out var n))
                    continue;

                AutomationProperties.SetName(b, n.Name);
                if (n.Key.Length > 0)
                    AutomationProperties.SetAcceleratorKey(b, n.Key);

                bool isLayerButton = path.EndsWith("LayerCommand", StringComparison.Ordinal);
                if (b.Parent is Panel panel)
                {
                    if (isLayerButton) layerButtons = panel;
                    else slotButtons = panel;
                }

                if (notImplemented.Contains(path))
                {
                    b.IsEnabled = false;
                    AutomationProperties.SetHelpText(b, "Not available yet.");
                }
                else if (isLayerButton)
                {
                    // With no layer selected these buttons have no command, and WPF would leave them enabled doing nothing.
                    var button = b;
                    button.IsEnabled = button.Command != null;
                    DependencyPropertyDescriptor.FromProperty(ButtonBase.CommandProperty, typeof(Button))
                        .AddValueChanged(button, (s, e) => button.IsEnabled = button.Command != null);
                }
            }
        }

        void NameParameterControls()
        {
            foreach (var slider in LogicalDescendants(view).OfType<Slider>().ToList())
            {
                var path = BindingPath(slider, RangeBase.ValueProperty);
                if (path == "VolumedB")
                {
                    firstParameter = ReplaceWithDescribedSlider(slider, "Wave volume", 1, 6);
                }
                else if (path.EndsWith("Wavetable.Volume", StringComparison.Ordinal))
                {
                    var s = ReplaceWithDescribedSlider(slider, "Preview volume", 1, 6);
                    if (s != null)
                        AutomationProperties.SetHelpText(s, "Volume of the wave and file previews.");
                }
            }

            foreach (var combo in LogicalDescendants(view).OfType<ComboBox>())
            {
                if (BindingPath(combo, Selector.SelectedIndexProperty) == "LoopMode")
                    AutomationProperties.SetName(combo, "Loop mode");
                else if (combo.Name == "machineBox")
                {
                    AutomationProperties.SetName(combo, "Player machine");
                    AutomationProperties.SetHelpText(combo, "The machine that plays the wave preview and whose envelopes are edited here.");
                }
                else if (combo.Name == "envelopeBox")
                    AutomationProperties.SetName(combo, "Envelope");
            }

            foreach (var check in LogicalDescendants(view).OfType<CheckBox>())
            {
                var path = BindingPath(check, ToggleButton.IsCheckedProperty);
                if (path.EndsWith("Envelope.IsEnabled", StringComparison.Ordinal))
                {
                    AutomationProperties.SetName(check, "Envelope enabled");
                    AutomationProperties.SetHelpText(check, "Space turns the envelope on or off. Enter edits it when it is on.");
                    if (envelopeEnabledBox == null)
                    {
                        envelopeEnabledBox = check;
                        // The envelope can only be edited while it is on (the theme disables it otherwise): Enter goes there.
                        check.PreviewKeyDown += (s, e) =>
                        {
                            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                            {
                                FocusPane(Pane.Envelope, true);
                                e.Handled = true;
                            }
                        };
                        check.Checked += (s, e) =>
                        {
                            if (check.IsKeyboardFocused) ScreenReader.Announce("Envelope on. Enter edits it.");
                        };
                    }
                }
                else if (path.EndsWith("StickyFocus", StringComparison.Ordinal))
                    AutomationProperties.SetHelpText(check, "When on, the selected wave stays selected after loading. When off, the next empty wave is selected.");
                else if (path.EndsWith("MetadataChecked", StringComparison.Ordinal))
                    AutomationProperties.SetHelpText(check, "Shows the metadata editor for the selected file.");
            }
        }

        /// <summary>
        /// Puts a <see cref="DescribedSlider"/> with the same binding in place of a theme slider, so the
        /// screen reader says "-6 dB" instead of a bare number. Keeps the theme's slider style.
        /// </summary>
        static DescribedSlider ReplaceWithDescribedSlider(Slider old, string name, double smallChange, double largeChange)
        {
            if (old.Parent is not Panel parent)
            {
                AutomationProperties.SetName(old, name);
                old.SmallChange = smallChange;
                old.LargeChange = largeChange;
                return null;
            }

            var binding = BindingOperations.GetBinding(old, RangeBase.ValueProperty);
            var s = new DescribedSlider
            {
                Minimum = old.Minimum,
                Maximum = old.Maximum,
                Width = old.Width,
                MinWidth = old.MinWidth,
                Margin = old.Margin,
                HorizontalAlignment = old.HorizontalAlignment,
                VerticalAlignment = old.VerticalAlignment,
                ToolTip = old.ToolTip,
                SmallChange = smallChange,
                LargeChange = largeChange,
                Describer = v => string.Format("{0:0.#} dB", v),
            };
            s.SetResourceReference(FrameworkElement.StyleProperty, typeof(Slider));
            Grid.SetRow(s, Grid.GetRow(old));
            Grid.SetColumn(s, Grid.GetColumn(old));
            Grid.SetRowSpan(s, Grid.GetRowSpan(old));
            Grid.SetColumnSpan(s, Grid.GetColumnSpan(old));
            AutomationProperties.SetName(s, name);

            int i = parent.Children.IndexOf(old);
            BindingOperations.ClearAllBindings(old);
            parent.Children.RemoveAt(i);
            parent.Children.Insert(i, s);
            if (binding != null)
                BindingOperations.SetBinding(s, RangeBase.ValueProperty, binding);
            return s;
        }

        // ------------------------------------------------------------------ panes

        /// <summary>
        /// Undo / redo of the wave envelope while its keyboard editor has the focus (it keeps its own history).
        /// False: not there, the wavetable's undo applies.
        /// </summary>
        public bool TryEnvelopeUndoRedo(bool redo)
        {
            var editor = envelopeControl?.KeyboardEditor;
            if (editor == null || !editor.IsKeyboardFocused)
                return false;
            var command = editor.Commands.FirstOrDefault(c => c.Gesture == (redo ? "Ctrl+Y" : "Ctrl+Z"));
            if (command == null)
                return false;
            command.Execute();
            return true;
        }

        /// <summary>Focus the wave list (when the view is shown).</summary>
        public void FocusWavesLater()
        {
            view.Dispatcher.BeginInvoke(new Action(() =>
            {
                Setup();
                if (!view.IsKeyboardFocusWithin || Keyboard.FocusedElement == view)
                    FocusPane(Pane.Waves, false);
            }), DispatcherPriority.Input);
        }

        Pane CurrentPane()
        {
            var focused = Keyboard.FocusedElement as DependencyObject;
            bool Within(DependencyObject container) => container != null && focused != null &&
                (container == focused || (focused is Visual && container is Visual && ((Visual)container).IsAncestorOf(focused)));

            if (Within(fileBrowser)) return Pane.Files;
            if (Within(layerGrid) || Within(layerButtons)) return Pane.Layers;
            if (Within(waveformControl) || focused == editorTab) return Pane.Editor;
            if (Within(envelopeControl)) return Pane.Envelope;
            if (focused != null && focused == envelopeEnabledBox && envelopeControl?.Envelope?.IsEnabled != true) return Pane.Envelope;
            if (Within(tabs)) return Pane.Parameters;
            return Pane.Waves;
        }

        public void CyclePane(int direction)
        {
            var order = new[] { Pane.Waves, Pane.Files, Pane.Layers, Pane.Editor, Pane.Parameters, Pane.Envelope };
            int i = Array.IndexOf(order, CurrentPane());
            for (int step = 1; step <= order.Length; step++)
            {
                var next = order[((i + direction * step) % order.Length + order.Length) % order.Length];
                if (FocusPane(next, false))
                    return;
            }
        }

        bool FocusPane(Pane pane, bool explain)
        {
            switch (pane)
            {
                case Pane.Waves:
                    if (waves == null) return false;
                    if (waves.SelectedIndex < 0 && waves.Items.Count > 0)
                        waves.SelectedIndex = 0;
                    AccessibleMachineView.FocusSelectedItem(waves);
                    return true;

                case Pane.Files:
                    if (fileBrowser == null) return false;
                    fileBrowser.FocusSelectedItem();
                    ScreenReader.Announce(fileBrowser.DescribeFolder(), false);
                    return true;

                case Pane.Layers:
                    if (layerGrid == null || !layerGrid.IsEnabled || layerGrid.Items.Count == 0)
                    {
                        if (explain) ScreenReader.Announce($"No layers. Wave {SelectedSlot?.NumberString} is empty.");
                        return false;
                    }
                    FocusLayerCell();
                    return true;

                case Pane.Editor:
                    if (tabs == null || !tabs.IsEnabled || editorTab == null || waveformControl?.Editor == null)
                    {
                        if (explain) ScreenReader.Announce($"No waveform to edit. Wave {SelectedSlot?.NumberString} is empty.");
                        return false;
                    }
                    tabs.SelectedItem = editorTab;
                    view.Dispatcher.BeginInvoke(new Action(() => waveformControl.Editor.FocusEditor()), DispatcherPriority.Loaded);
                    return true;

                case Pane.Parameters:
                    if (tabs == null || !tabs.IsEnabled || parametersTab == null)
                    {
                        if (explain) ScreenReader.Announce($"No parameters. Wave {SelectedSlot?.NumberString} is empty.");
                        return false;
                    }
                    tabs.SelectedItem = parametersTab;
                    view.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (firstParameter != null && firstParameter.IsVisible && firstParameter.Focus())
                            return;
                        parametersTab.Focus();
                    }), DispatcherPriority.Loaded);
                    return true;

                case Pane.Envelope:
                    if (tabs == null || !tabs.IsEnabled || parametersTab == null || envelopeControl == null)
                    {
                        if (explain) ScreenReader.Announce($"No envelope. Wave {SelectedSlot?.NumberString} is empty.");
                        return false;
                    }
                    if (envelopeControl.Envelope == null)
                    {
                        if (explain) ScreenReader.Announce(SelectedSlot?.SelectedWavePlayerMachine?.Machine == null
                            ? "No envelope. Choose the machine that plays the wave in the wave parameters first."
                            : "No envelope: the machine that plays the wave has no wave envelopes.");
                        return false;
                    }
                    tabs.SelectedItem = parametersTab;
                    if (!envelopeControl.Envelope.IsEnabled)
                    {
                        // A switched-off envelope can't be edited: go to its "Envelope enabled" box instead.
                        if (envelopeEnabledBox == null) return false;
                        view.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            envelopeEnabledBox.Focus();
                            ScreenReader.Announce($"{envelopeControl.EnvelopeTitle?.Invoke() ?? "Envelope"}. Space turns it on, then Enter edits it.");
                        }), DispatcherPriority.Loaded);
                        return true;
                    }
                    view.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        envelopeControl.KeyboardEditor.Focus();
                        Keyboard.Focus(envelopeControl.KeyboardEditor);
                    }), DispatcherPriority.Loaded);
                    return true;
            }
            return false;
        }

        void FocusLayerCell()
        {
            if (layerGrid.SelectedIndex < 0)
                layerGrid.SelectedIndex = 0;
            layerGrid.UpdateLayout();
            layerGrid.ScrollIntoView(layerGrid.SelectedItem);
            if (layerGrid.Columns.Count > 0)
                layerGrid.CurrentCell = new DataGridCellInfo(layerGrid.SelectedItem, layerGrid.Columns[0]);

            if (layerGrid.ItemContainerGenerator.ContainerFromIndex(layerGrid.SelectedIndex) is DataGridRow row)
            {
                var presenter = FindVisualChild<DataGridCellsPresenter>(row);
                if (presenter?.ItemContainerGenerator.ContainerFromIndex(0) is DataGridCell cell && cell.Focus())
                    return;
                row.Focus();
                return;
            }
            layerGrid.Focus();
        }

        static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                var found = FindVisualChild<T>(child);
                if (found != null) return found;
            }
            return null;
        }

        void FocusSearchBox()
        {
            if (fileBrowser?.FindName("searchBox") is TextBox box)
                box.Focus();
        }

        // ------------------------------------------------------------------ keyboard

        static bool IsTextInput(object source) =>
            source is TextBoxBase || (source is DependencyObject d && FindAncestor<ComboBox>(d) is ComboBox c && c.IsDropDownOpen);

        static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T t) return t;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        void View_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;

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

            bool inEditor = waveformControl != null && waveformControl.IsKeyboardFocusWithin;

            // Folder path: Ctrl+L or Alt+D, as in Explorer (in the waveform editor Ctrl+L sets the loop).
            if ((pathCommand.Matches(e) && !inEditor) || (e.Key == Key.System && e.SystemKey == Key.D && mods == ModifierKeys.Alt))
            {
                if (pathCommand.CanExecute()) pathCommand.Execute();
                e.Handled = true;
                return;
            }

            // Escape from anywhere returns to the wave list; text boxes, open drop-downs and cell editing keep their own Escape.
            // The waveform editor handles Escape itself (clear the selection first, then back to the waves).
            if (e.Key == Key.Escape && mods == ModifierKeys.None && !IsTextInput(e.OriginalSource) && !inEditor &&
                waves != null && !waves.IsKeyboardFocusWithin)
            {
                if (layerGrid != null && layerGrid.IsKeyboardFocusWithin && FindAncestor<DataGridCell>(e.OriginalSource as DependencyObject)?.IsEditing == true)
                    return;
                FocusPane(Pane.Waves, false);
                e.Handled = true;
                return;
            }

            // Undo in the lists and the waveform editor (the main window leaves Ctrl+Z to the wavetable view).
            if (e.Key == Key.Z && mods == ModifierKeys.Control &&
                ((waves != null && waves.IsKeyboardFocusWithin) || (fileBrowser != null && fileBrowser.ListView.IsKeyboardFocusWithin) || inEditor))
            {
                Global.Buzz.ExecuteCommand(BuzzCommand.Undo);
                e.Handled = true;
            }
        }

        void Waves_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (IsTextInput(e.OriginalSource))
                return;

            var mods = Keyboard.Modifiers;
            ViewCommand c = null;
            if (mods == ModifierKeys.None)
            {
                switch (e.Key)
                {
                    case Key.Space: c = playCommand; break;
                    case Key.Delete: c = clearCommand; break;
                    case Key.Return:
                        FocusPane(Pane.Files, true);
                        e.Handled = true;
                        return;
                }
            }
            else if (mods == ModifierKeys.Shift && e.Key == Key.Space) c = stopCommand;
            else if (mods == ModifierKeys.Control && e.Key == Key.C) c = copyCommand;
            else if (mods == ModifierKeys.Control && e.Key == Key.V) c = pasteCommand;

            if (c != null)
            {
                if (c.CanExecute())
                    c.Execute();
                else if (c != pasteCommand)
                    ScreenReader.Announce($"Wave {SelectedSlot?.NumberString} is empty.");
                else
                    ScreenReader.Announce("Nothing to paste.");
                e.Handled = true;
            }
        }

        // Main window Copy / Paste (Edit menu) in the wavetable view.
        public void CopySelectedWave() { if (copyCommand.CanExecute()) copyCommand.Execute(); else ScreenReader.Announce("Nothing to copy."); }
        public void PasteIntoSelectedWave() { if (pasteCommand.CanExecute()) pasteCommand.Execute(); else ScreenReader.Announce("Nothing to paste."); }
    }
}
