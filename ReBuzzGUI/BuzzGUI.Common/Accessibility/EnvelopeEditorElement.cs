using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// A focusable envelope editor for the keyboard and screen readers, usable for any
    /// <see cref="IEnvelopePointSource"/>. It also draws the envelope, so sighted users see what happens.
    ///
    /// Keys (only navigation keys, Enter, Delete, Escape, and Ctrl/Shift combinations of them; no letters or
    /// symbol keys, so they work on every keyboard layout):
    ///   Left/Right, Home/End   previous/next, first/last point
    ///   Up/Down                value by a step; Shift+Up/Down a fine step; Page Up/Down a big step
    ///   Ctrl+Up/Down           value to maximum/minimum
    ///   Shift+Left/Right       move the point in time by the small grid (tick); Ctrl+Shift+Left/Right by the large one (beat)
    ///   Enter                  type the time and value
    ///   Shift+Enter            add a point; Delete or Shift+Backspace deletes the point
    ///   Ctrl+Space             freeze/unfreeze the point; Ctrl+Shift+Space unfreeze all
    ///   Ctrl+Z / Ctrl+Y        undo/redo
    ///   Ctrl+I                 speak everything about the point
    ///   Escape                 <see cref="LeaveRequested"/>
    ///   Applications key or Shift+F10: menu with all of the above
    /// </summary>
    public class EnvelopeEditorElement : FrameworkElement
    {
        public EnvelopePointEditor Editor { get; }

        /// <summary>Every point command, for the context menu and for a menu bar.</summary>
        public IReadOnlyList<ViewCommand> Commands { get; private set; }

        /// <summary>
        /// False: draw only the focus frame and the current point, on top of another control that draws the
        /// envelope itself (the wave envelope). <see cref="PointLocator"/> then places the current point.
        /// </summary>
        public bool DrawsEnvelope { get; set; } = true;

        /// <summary>Where a point is on screen, for <see cref="DrawsEnvelope"/> = false.</summary>
        public Func<EnvelopePointData, Point>? PointLocator { get; set; }

        /// <summary>Escape: the host moves focus back (to its list of envelopes).</summary>
        public event Action? LeaveRequested;

        /// <summary>Raised after every change made from here (the host updates its lists).</summary>
        public event Action? Edited;

        DateTime quietUntil = DateTime.MinValue;
        readonly string smallStepName, largeStepName;
        readonly bool freezing;

        /// <param name="freezing">The envelope has frozen (locked) points: Ctrl+Space freezes, Ctrl+Shift+Space unfreezes all.</param>
        /// <param name="markerName">The envelope has one marked point, e.g. "sustain": Ctrl+Space sets or clears it (when there is no freezing).</param>
        public EnvelopeEditorElement(EditHistory history, string smallStepName = "tick", string largeStepName = "beat",
            bool freezing = true, string? markerName = null)
        {
            this.smallStepName = smallStepName;
            this.largeStepName = largeStepName;
            this.freezing = freezing;
            Editor = new EnvelopePointEditor(history) { MarkerName = markerName, HasFreezing = freezing };
            Focusable = true;
            FocusVisualStyle = null;
            MinHeight = 120;
            MinWidth = 240;
            ClipToBounds = true;
            AutomationProperties.SetName(this, "Envelope points");
            AutomationProperties.SetHelpText(this,
                "Left and Right go between points, Up and Down change the value, Shift+Left and Right move the point in time, " +
                "Shift+Enter adds a point, Delete deletes it, Enter types exact values. Applications key for all commands.");

            Commands = BuildCommands();
            ContextMenu = ViewCommand.MakeContextMenu(Commands);

            PreviewKeyDown += OnPreviewKeyDown;
            GotKeyboardFocus += (s, e) =>
            {
                InvalidateVisual();
                if (e.NewFocus != this || e.OldFocus is MenuItem || e.OldFocus is ContextMenu)
                    return;
                if (e.OldFocus is DependencyObject old && Window.GetWindow(old) is Window w && w != Window.GetWindow(this))
                    return;   // back from a dialog: the command speaks its own result
                if (DateTime.Now < quietUntil)
                    return;
                ScreenReader.Announce(FocusText(), false);
            };
            LostKeyboardFocus += (s, e) =>
            {
                InvalidateVisual();
                if (e.NewFocus is MenuItem || e.NewFocus is ContextMenu)
                    quietUntil = DateTime.Now.AddSeconds(30);
                else
                    quietUntil = DateTime.MinValue;
            };
            MouseDown += (s, e) => Focus();
        }

        public IEnvelopePointSource? Source
        {
            get => Editor.Source;
            set
            {
                Editor.Source = value;
                Refresh();
            }
        }

        /// <summary>Adds commands of the envelope's owner (invert, reset...) before Undo in the menu.</summary>
        public void AddCommands(params ViewCommand[] commands)
        {
            var list = Commands.ToList();
            int at = list.FindIndex(c => c.Gesture == "Ctrl+Z");
            if (at < 0) at = list.Count;
            list.InsertRange(at, commands.Append(ViewCommand.Separator));
            Commands = list;
            ContextMenu = ViewCommand.MakeContextMenu(Commands);
        }

        /// <summary>Call after the envelope changed elsewhere (mouse, another view, undo in the host).</summary>
        public void Refresh()
        {
            Editor.Revalidate();
            InvalidateVisual();
        }

        string FocusText() => Editor.IsAvailable ? $"{Source!.Title}. {Editor.DescribeCurrent()}" : Editor.Unavailable;

        public string AccessibleStatus => Editor.IsAvailable ? Editor.DescribeCurrent() : Editor.Unavailable;

        void Say(string text, bool changed)
        {
            ScreenReader.Announce(text);
            InvalidateVisual();
            if (changed) Edited?.Invoke();
        }

        IReadOnlyList<ViewCommand> BuildCommands()
        {
            bool Can() => Editor.IsAvailable;
            return new[]
            {
                new ViewCommand { Header = "_Next point", Gesture = "Right", Key = Key.Right, Execute = () => Say(Editor.Next(), false), CanExecute = Can },
                new ViewCommand { Header = "_Previous point", Gesture = "Left", Key = Key.Left, Execute = () => Say(Editor.Previous(), false), CanExecute = Can },
                new ViewCommand { Header = "_First point", Gesture = "Home", Key = Key.Home, Execute = () => Say(Editor.First(), false), CanExecute = Can },
                new ViewCommand { Header = "_Last point", Gesture = "End", Key = Key.End, Execute = () => Say(Editor.Last(), false), CanExecute = Can },
                ViewCommand.Separator,
                ViewCommand.Submenu("_Value",
                    new ViewCommand { Header = "_Up", Gesture = "Up", Key = Key.Up, Execute = () => Say(Editor.ChangeValue(+1, EnvelopeValueStep.Normal), true), CanExecute = Can },
                    new ViewCommand { Header = "_Down", Gesture = "Down", Key = Key.Down, Execute = () => Say(Editor.ChangeValue(-1, EnvelopeValueStep.Normal), true), CanExecute = Can },
                    new ViewCommand { Header = "Up a _little", Gesture = "Shift+Up", Key = Key.Up, Modifiers = ModifierKeys.Shift, Execute = () => Say(Editor.ChangeValue(+1, EnvelopeValueStep.Fine), true), CanExecute = Can },
                    new ViewCommand { Header = "Down a l_ittle", Gesture = "Shift+Down", Key = Key.Down, Modifiers = ModifierKeys.Shift, Execute = () => Say(Editor.ChangeValue(-1, EnvelopeValueStep.Fine), true), CanExecute = Can },
                    new ViewCommand { Header = "Up a _lot", Gesture = "Page Up", Key = Key.PageUp, Execute = () => Say(Editor.ChangeValue(+1, EnvelopeValueStep.Coarse), true), CanExecute = Can },
                    new ViewCommand { Header = "Down a l_ot", Gesture = "Page Down", Key = Key.PageDown, Execute = () => Say(Editor.ChangeValue(-1, EnvelopeValueStep.Coarse), true), CanExecute = Can },
                    new ViewCommand { Header = "_Maximum", Gesture = "Ctrl+Up", Key = Key.Up, Modifiers = ModifierKeys.Control, Execute = () => Say(Editor.SetValueToLimit(true), true), CanExecute = Can },
                    new ViewCommand { Header = "Mi_nimum", Gesture = "Ctrl+Down", Key = Key.Down, Modifiers = ModifierKeys.Control, Execute = () => Say(Editor.SetValueToLimit(false), true), CanExecute = Can }),
                ViewCommand.Submenu("_Time",
                    new ViewCommand { Header = "_Later by a " + smallStepName, Gesture = "Shift+Right", Key = Key.Right, Modifiers = ModifierKeys.Shift, Execute = () => Say(Editor.MoveTime(+1, false), true), CanExecute = Can },
                    new ViewCommand { Header = "_Earlier by a " + smallStepName, Gesture = "Shift+Left", Key = Key.Left, Modifiers = ModifierKeys.Shift, Execute = () => Say(Editor.MoveTime(-1, false), true), CanExecute = Can },
                    new ViewCommand { Header = "Later by a " + largeStepName, Gesture = "Ctrl+Shift+Right", Key = Key.Right, Modifiers = ModifierKeys.Control | ModifierKeys.Shift, Execute = () => Say(Editor.MoveTime(+1, true), true), CanExecute = Can },
                    new ViewCommand { Header = "Earlier by a " + largeStepName, Gesture = "Ctrl+Shift+Left", Key = Key.Left, Modifiers = ModifierKeys.Control | ModifierKeys.Shift, Execute = () => Say(Editor.MoveTime(-1, true), true), CanExecute = Can }),
                new ViewCommand { Header = "_Edit time and value...", Gesture = "Enter", Key = Key.Enter, Execute = EditExact, CanExecute = Can },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Add point", Gesture = "Shift+Enter", Key = Key.Enter, Modifiers = ModifierKeys.Shift, Execute = () => Say(Editor.AddPoint(), true), CanExecute = Can },
                new ViewCommand { Header = "_Delete point", Gesture = "Delete", Key = Key.Delete, Execute = () => Say(Editor.DeletePoint(), true), CanExecute = Can },
                new ViewCommand { Header = "Delete point", Gesture = "Shift+Backspace", Key = Key.Back, Modifiers = ModifierKeys.Shift, Execute = () => Say(Editor.DeletePoint(), true), CanExecute = Can, IsHiddenFromMenu = true },
                ViewCommand.Separator,
            }.Concat(freezing ? new[]
            {
                new ViewCommand { Header = "_Freeze or unfreeze point", Gesture = "Ctrl+Space", Key = Key.Space, Modifiers = ModifierKeys.Control, Execute = () => Say(Editor.ToggleFrozen(), true), CanExecute = Can },
                new ViewCommand { Header = "Unfree_ze all points", Gesture = "Ctrl+Shift+Space", Key = Key.Space, Modifiers = ModifierKeys.Control | ModifierKeys.Shift, Execute = () => Say(Editor.SetAllFrozen(false), true), CanExecute = Can },
                new ViewCommand { Header = "Freeze all p_oints", Execute = () => Say(Editor.SetAllFrozen(true), true), CanExecute = Can },
                ViewCommand.Separator,
            } : Editor.MarkerName != null ? new[]
            {
                new ViewCommand { Header = $"_{Capitalize(Editor.MarkerName)} point here or none", Gesture = "Ctrl+Space", Key = Key.Space, Modifiers = ModifierKeys.Control, Execute = () => Say(Editor.ToggleMarker(), true), CanExecute = Can },
                ViewCommand.Separator,
            } : Array.Empty<ViewCommand>()).Concat(new[]
            {
                new ViewCommand { Header = "_Undo", Gesture = "Ctrl+Z", Key = Key.Z, Modifiers = ModifierKeys.Control, Execute = () => Say(Editor.Undo(), true), CanExecute = () => Editor.History.CanUndo },
                new ViewCommand { Header = "_Redo", Gesture = "Ctrl+Y", Key = Key.Y, Modifiers = ModifierKeys.Control, Execute = () => Say(Editor.Redo(), true), CanExecute = () => Editor.History.CanRedo },
                new ViewCommand { Header = "Redo", Gesture = "Ctrl+Shift+Z", Key = Key.Z, Modifiers = ModifierKeys.Control | ModifierKeys.Shift, Execute = () => Say(Editor.Redo(), true), CanExecute = () => Editor.History.CanRedo, IsHiddenFromMenu = true },
                ViewCommand.Separator,
                new ViewCommand { Header = "_Speak point details", Gesture = "Ctrl+I", Key = Key.I, Modifiers = ModifierKeys.Control, Execute = () => Say(Editor.Status(), false) },
            }).ToList();
        }

        static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        void EditExact()
        {
            if (!Editor.IsAvailable) { ScreenReader.Announce(Editor.Unavailable); return; }
            var src = Source!;
            var pts = src.GetPoints();
            var p = pts[Editor.Index];
            bool timeFixed = Editor.Index == 0 || Editor.Index == pts.Count - 1;
            var fields = new List<(string Label, string Text)>();
            if (!timeFixed) fields.Add((src.TimeEditLabel, src.FormatTimeForEdit(p.Time)));
            fields.Add((src.ValueEditLabel, src.FormatValueForEdit(p.Value)));
            var owner = Window.GetWindow(this);
            var result = TextPrompt.AskFields($"Point {Editor.Index + 1}", fields, owner);
            owner?.Activate();
            Focus();
            Keyboard.Focus(this);
            if (result == null)
            {
                ScreenReader.Announce("Cancelled. " + Editor.DescribeCurrent());
                return;
            }
            string? time = timeFixed ? null : result[0];
            string value = result[timeFixed ? 0 : 1];
            Say(Editor.SetExact(time, value), true);
        }

        void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                LeaveRequested?.Invoke();
                return;
            }
            if (ViewCommand.TryExecute(Commands, e))
                e.Handled = true;
        }

        // ------------------------------------------------------------------ drawing

        static readonly Brush Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
        static readonly Pen LinePen = new Pen(Brushes.Orange, 2);
        static readonly Pen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1);
        static readonly Pen FocusPen = new Pen(Brushes.White, 1) { DashStyle = DashStyles.Dash };

        protected override void OnRender(DrawingContext dc)
        {
            var r = new Rect(0, 0, ActualWidth, ActualHeight);
            if (!DrawsEnvelope)
            {
                // On top of a control that draws the envelope: transparent, a focus frame and the current point.
                dc.DrawRectangle(Brushes.Transparent, null, r);
                if (!IsKeyboardFocused) return;
                dc.DrawRectangle(null, FocusPen, new Rect(0.5, 0.5, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1)));
                if (Editor.IsAvailable && PointLocator != null)
                {
                    var c = PointLocator(Source!.GetPoints()[Editor.Index]);
                    dc.DrawEllipse(null, new Pen(Brushes.Yellow, 2), c, 8, 8);
                }
                return;
            }
            dc.DrawRectangle(Background, null, r);
            if (IsKeyboardFocused)
                dc.DrawRectangle(null, FocusPen, new Rect(0.5, 0.5, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1)));

            if (!Editor.IsAvailable || r.Width < 10 || r.Height < 10)
            {
                var ft = new FormattedText(Editor.Unavailable, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 12, Brushes.Gray, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft, new Point(8, 8));
                return;
            }

            var pts = Source!.GetPoints();
            double length = pts[pts.Count - 1].Time;
            if (length <= 0) length = 1;
            const double margin = 8;
            double w = r.Width - 2 * margin, h = r.Height - 2 * margin;
            Point P(EnvelopePointData p) => new Point(margin + w * p.Time / length, margin + h * (1 - p.Value));

            double beat = Source.LargeTimeStep;
            if (beat > 0 && length / beat < 200)
                for (double t = beat; t < length; t += beat)
                {
                    double x = margin + w * t / length;
                    dc.DrawLine(GridPen, new Point(x, margin), new Point(x, margin + h));
                }

            for (int i = 1; i < pts.Count; i++)
                dc.DrawLine(LinePen, P(pts[i - 1]), P(pts[i]));

            for (int i = 0; i < pts.Count; i++)
            {
                bool current = i == Editor.Index;
                var fill = pts[i].Frozen ? Brushes.SteelBlue : Brushes.Orange;
                double size = current ? 6 : 4;
                dc.DrawRectangle(fill, new Pen(current ? Brushes.White : Brushes.Black, current ? 2 : 1),
                    new Rect(P(pts[i]).X - size, P(pts[i]).Y - size, size * 2, size * 2));
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new EnvelopeEditorElementAutomationPeer(this);
    }

    public class EnvelopeEditorElementAutomationPeer : FrameworkElementAutomationPeer, IValueProvider
    {
        public EnvelopeEditorElementAutomationPeer(EnvelopeEditorElement owner) : base(owner) { }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetLocalizedControlTypeCore() => "envelope";
        protected override string GetClassNameCore() => "EnvelopeEditorElement";
        protected override bool IsContentElementCore() => true;
        protected override bool IsControlElementCore() => true;

        public override object GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);

        bool IValueProvider.IsReadOnly => true;
        string IValueProvider.Value => ((EnvelopeEditorElement)Owner).AccessibleStatus;
        void IValueProvider.SetValue(string value) => throw new InvalidOperationException("The envelope is changed with the keyboard.");
    }
}
