using BuzzGUI.Common;
using BuzzGUI.Common.Accessibility;
using BuzzGUI.Common.DSP;
using BuzzGUI.Common.Settings;
using BuzzGUI.Interfaces;
using BuzzGUI.WaveformControl.Actions;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;

namespace BuzzGUI.WaveformControl
{
    /// <summary>
    /// Keyboard and screen reader use of the waveform editor, built for chopping and editing samples
    /// without seeing the waveform: a cursor and a selection moved by keys, positions spoken in the unit
    /// of choice, hits (attacks) to jump between, previews to listen to, and every edit in menus with
    /// its key and a spoken result.
    ///
    /// Only arrows, Home/End, Page Up/Down, Space, Enter, Delete and Escape work without a modifier;
    /// every other command is a Ctrl or Ctrl+Shift combination (no single letters, no symbol keys, so it
    /// works the same on every keyboard layout).
    /// </summary>
    public sealed class WaveformEditorAccessibility
    {
        readonly WaveformControl control;
        readonly WaveformElement element;

        int anchor = -1;                                  // the fixed end of a keyboard selection
        readonly Dictionary<WaveEditorUnit, int> stepIndex = new();
        int editVersion;
        DateTime lastFocusSummary = DateTime.MinValue;

        // hit cache
        List<int> hits;
        object hitsWave;
        int hitsLength, hitsVersion = -1;
        WaveEditorHitSensitivity hitsSensitivity;

        /// <summary>Every command of the editor, for the context menu and the Wave menu.</summary>
        public IReadOnlyList<ViewCommand> Commands { get; }

        /// <summary>Escape with nothing selected: the wavetable view moves focus back to the wave list.</summary>
        public event Action LeaveRequested;

        public WaveformEditorAccessibility(WaveformControl control, WaveformElement element)
        {
            this.control = control;
            this.element = element;

            element.Focusable = true;
            AutomationProperties.SetName(element, "Waveform editor");
            AutomationProperties.SetHelpText(element,
                "Arrows move, Shift+arrows select, Ctrl+arrows jump between hits, Space plays, Enter saves the selection as a new wave. Applications key for all commands.");
            element.AccessibleStatus = () => Wave == null ? "no wave" : PositionSummary();
            element.PreviewKeyDown += Element_PreviewKeyDown;
            element.GotKeyboardFocus += (s, e) =>
            {
                // Only when arriving from elsewhere: not when a menu or dialog hands focus back (that happens
                // several times in a row, and the command speaks its own result).
                if (e.NewFocus != element || e.OldFocus is System.Windows.Controls.MenuItem || e.OldFocus is System.Windows.Controls.ContextMenu)
                    return;
                // Back from a dialog (chop name, gain...): the command speaks its own result.
                if (e.OldFocus is DependencyObject old && Window.GetWindow(old) is Window w && w != Window.GetWindow(element))
                    return;
                if ((DateTime.Now - lastFocusSummary).TotalSeconds < 1.5)
                    return;
                lastFocusSummary = DateTime.Now;
                ScreenReader.Announce(FocusSummary(), false);
            };
            element.LostKeyboardFocus += (s, e) =>
            {
                if (e.NewFocus is System.Windows.Controls.MenuItem || e.NewFocus is System.Windows.Controls.ContextMenu)
                    lastFocusSummary = DateTime.Now.AddSeconds(30);   // back from the menu: stay quiet
                else if (lastFocusSummary > DateTime.Now)
                    lastFocusSummary = DateTime.MinValue;
            };

            Commands = BuildCommands();
        }

        /// <summary>Runs <paramref name="action"/> (undo, redo...) and puts the cursor and selection back where they were.</summary>
        public void KeepPosition(Action action)
        {
            if (Wave == null)
            {
                action();
                return;
            }
            int cursor = Cursor, s = Sel.StartSample, e = Sel.EndSample, a = anchor;
            action();
            editVersion++;
            if (Wave != null)
                ApplyStateAfterEdit(cursor, s, e, a);
        }

        public void FocusEditor()
        {
            element.Focus();
            Keyboard.Focus(element);
        }

        // ------------------------------------------------------------------ state

        WaveformVM Vm => control.DataContext as WaveformVM;
        IWaveformBase Wave => element.Waveform;
        int Length => Wave?.SampleCount ?? 0;
        int Rate => Wave != null && Wave.SampleRate > 0 ? Wave.SampleRate : 44100;
        int Cursor => element.PlayCursor.OffsetSamples;
        WaveformSelection Sel => element.Selection;
        bool HasSelection => Wave != null && Sel.IsActive();
        static AccessibilitySettings Settings => Global.AccessibilitySettings;

        IWave SourceWave
        {
            get
            {
                var vm = Vm;
                if (vm?.SelectedWave != null && Wave is IWaveLayer l && vm.SelectedWave.Layers.Contains(l))
                    return vm.SelectedWave;
                return vm?.Wavetable?.Waves.FirstOrDefault(w => w != null && Wave is IWaveLayer layer && w.Layers.Contains(layer)) ?? vm?.SelectedWave;
            }
        }

        int LayerIndex => Wave is IWaveLayer l ? Math.Max(0, WaveCommandHelpers.GetLayerIndex(l)) : 0;

        int Clamp(int pos) => Math.Max(0, Math.Min(Length, pos));

        int GetAnchor()
        {
            if (!HasSelection) return Cursor;
            if (anchor == Sel.StartSample || anchor == Sel.EndSample) return anchor;
            return Math.Abs(Cursor - Sel.StartSample) <= Math.Abs(Cursor - Sel.EndSample) ? Sel.EndSample : Sel.StartSample;
        }

        /// <summary>Puts the cursor and the selection where we want them (edits reset them to the start of the wave).</summary>
        void ApplyState(int cursor, int selStart, int selEnd, int anchorPos)
        {
            if (Wave == null) return;
            cursor = Clamp(cursor);
            selStart = Clamp(selStart);
            selEnd = Clamp(selEnd);

            Sel.Reset(cursor);
            element.PlayCursor.OffsetSamples = cursor;
            if (selEnd > selStart)
            {
                Sel.StartSample = selStart;
                Sel.EndSample = selEnd;
                Sel.AdjustmentTarget = cursor <= selStart ? AdjustmentTargetValue.Start : AdjustmentTargetValue.End;
                anchor = anchorPos;
            }
            else
            {
                Sel.AdjustmentTarget = AdjustmentTargetValue.None;
                anchor = -1;
            }
            element.BringCursorIntoView();
        }

        /// <summary>Applies the state now and once more after the wavetable has finished reacting to an edit.</summary>
        void ApplyStateAfterEdit(int cursor, int selStart, int selEnd, int anchorPos)
        {
            ApplyState(cursor, selStart, selEnd, anchorPos);
            element.Dispatcher.BeginInvoke(new Action(() => ApplyState(cursor, selStart, selEnd, anchorPos)), DispatcherPriority.Background);
        }

        static void Say(string text) => ScreenReader.Announce(text);

        bool NeedWave()
        {
            if (Wave != null) return true;
            Say("No wave to edit. Load a file into the selected wave first.");
            return false;
        }

        // ------------------------------------------------------------------ units

        WaveEditorUnit Unit => Settings.WaveEditorPositionUnit;

        static readonly double[] SecondSteps = { 0.001, 0.005, 0.01, 0.05, 0.1, 0.5, 1.0 };
        static readonly int[] SampleSteps = { 1, 10, 100, 1000, 10000 };
        static readonly double[] TickSteps = { 0.25, 1, -1, -4 };          // negative: beats
        static readonly int[] HexSteps = { 0x1, 0x10, 0x100, 0x1000 };

        int StepCount => Unit switch
        {
            WaveEditorUnit.Samples => SampleSteps.Length,
            WaveEditorUnit.BeatsAndTicks => TickSteps.Length,
            WaveEditorUnit.HexOffset => HexSteps.Length,
            _ => SecondSteps.Length,
        };

        int StepIndex
        {
            get
            {
                if (!stepIndex.TryGetValue(Unit, out var i))
                    i = Unit switch { WaveEditorUnit.BeatsAndTicks => 1, _ => 2 };
                return Math.Max(0, Math.Min(StepCount - 1, i));
            }
            set => stepIndex[Unit] = Math.Max(0, Math.Min(StepCount - 1, value));
        }

        int Tpb => Math.Max(1, Global.Buzz?.TPB ?? 4);
        double SamplesPerTick => Rate * 60.0 / (Math.Max(1, Global.Buzz?.BPM ?? 126) * Tpb);

        int StepSamples
        {
            get
            {
                switch (Unit)
                {
                    case WaveEditorUnit.Samples: return SampleSteps[StepIndex];
                    case WaveEditorUnit.HexOffset: return Math.Max(1, (int)Math.Round((double)HexSteps[StepIndex] * Length / 0xFFFE));
                    case WaveEditorUnit.BeatsAndTicks:
                        double t = TickSteps[StepIndex];
                        double ticks = t > 0 ? t : -t * Tpb;
                        return Math.Max(1, (int)Math.Round(ticks * SamplesPerTick));
                    default: return Math.Max(1, (int)Math.Round(SecondSteps[StepIndex] * Rate));
                }
            }
        }

        string StepText
        {
            get
            {
                switch (Unit)
                {
                    case WaveEditorUnit.Samples: return Plural(SampleSteps[StepIndex], "sample");
                    case WaveEditorUnit.HexOffset: return HexSteps[StepIndex].ToString("X", CultureInfo.InvariantCulture) + " hex";
                    case WaveEditorUnit.BeatsAndTicks:
                        double t = TickSteps[StepIndex];
                        return t == 0.25 ? "quarter tick" : t > 0 ? Plural((int)t, "tick") : Plural((int)-t, "beat");
                    case WaveEditorUnit.Milliseconds: return Plural((int)Math.Round(SecondSteps[StepIndex] * 1000), "millisecond");
                    default:
                        double s = SecondSteps[StepIndex];
                        return s >= 1 ? Plural((int)s, "second") : Plural((int)Math.Round(s * 1000), "millisecond");
                }
            }
        }

        static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

        string UnitName => Unit switch
        {
            WaveEditorUnit.Milliseconds => "milliseconds",
            WaveEditorUnit.Samples => "samples",
            WaveEditorUnit.HexOffset => "hex",
            WaveEditorUnit.BeatsAndTicks => "",
            _ => "seconds",
        };

        /// <summary>A position in the chosen unit, without the unit name (spoken on every move).</summary>
        string Pos(int sample)
        {
            var c = CultureInfo.InvariantCulture;
            switch (Unit)
            {
                case WaveEditorUnit.Samples: return sample.ToString(c);
                case WaveEditorUnit.Milliseconds: return (sample * 1000.0 / Rate).ToString("0", c);
                case WaveEditorUnit.HexOffset:
                    return Length > 0 ? ((int)Math.Round((double)sample / Length * 0xFFFE)).ToString("X4", c) : "0000";
                case WaveEditorUnit.BeatsAndTicks:
                    double ticks = sample / SamplesPerTick;
                    int beat = (int)Math.Floor(ticks / Tpb);
                    double tick = ticks - beat * Tpb;
                    return $"beat {beat + 1}, tick {tick.ToString("0.##", c)}";
                default: return (sample / (double)Rate).ToString("0.###", c);
            }
        }

        /// <summary>A length in the chosen unit, without the unit name.</summary>
        string Len(int samples)
        {
            var c = CultureInfo.InvariantCulture;
            switch (Unit)
            {
                case WaveEditorUnit.Samples: return samples.ToString(c);
                case WaveEditorUnit.Milliseconds: return (samples * 1000.0 / Rate).ToString("0", c);
                case WaveEditorUnit.HexOffset:
                    return Length > 0 ? ((int)Math.Round((double)samples / Length * 0xFFFE)).ToString("X4", c) : "0000";
                case WaveEditorUnit.BeatsAndTicks:
                    double ticks = samples / SamplesPerTick;
                    int beats = (int)Math.Floor(ticks / Tpb);
                    double rest = ticks - beats * Tpb;
                    string t = rest.ToString("0.##", c) + (rest == 1 ? " tick" : " ticks");
                    return beats == 0 ? t : (beats == 1 ? "1 beat " : beats + " beats ") + t;
                default: return (samples / (double)Rate).ToString("0.###", c);
            }
        }

        string WithUnit(string number) => UnitName.Length == 0 ? number : number + " " + UnitName;

        string SelectionText => HasSelection
            ? $"selected {Pos(Sel.StartSample)} to {Pos(Sel.EndSample)}, length {Len(Sel.LengthInSamples)}"
            : "no selection";

        string PositionSummary() => $"cursor {WithUnit(Pos(Cursor))}, {SelectionText}";

        string FocusSummary()
        {
            if (Wave == null)
                return "Empty. Load a file into the selected wave first.";
            var w = SourceWave;
            string name = w?.Name ?? "wave";
            string layer = w != null && w.Layers.Count > 1 ? $", layer {LayerIndex + 1} of {w.Layers.Count}" : "";
            return $"{name}{layer}, {WithUnit(Len(Length))} long. {PositionSummary()}.";
        }

        // ------------------------------------------------------------------ reading audio and hits

        float[] ReadMono(int start, int count)
        {
            var wave = Wave;
            start = Clamp(start);
            count = Math.Max(0, Math.Min(count, Length - start));
            var mono = new float[count];
            if (wave == null || count == 0) return mono;
            wave.GetDataAsFloat(mono, 0, 1, 0, start, count);
            if (wave.ChannelCount == 2)
            {
                var right = new float[count];
                wave.GetDataAsFloat(right, 0, 1, 1, start, count);
                for (int i = 0; i < count; i++) mono[i] = 0.5f * (mono[i] + right[i]);
            }
            return mono;
        }

        List<int> Hits()
        {
            var sensitivity = Settings.WaveEditorHitSensitivity;
            if (hits == null || hitsWave != Wave || hitsLength != Length || hitsVersion != editVersion || hitsSensitivity != sensitivity)
            {
                hits = Wave == null ? new List<int>() : WaveAnalysis.FindHits(ReadMono(0, Length), Rate, sensitivity);
                hitsWave = Wave;
                hitsLength = Length;
                hitsVersion = editVersion;
                hitsSensitivity = sensitivity;
            }
            return hits;
        }

        int? NextHit(int from) { foreach (var h in Hits()) if (h > from) return h; return null; }
        int? PreviousHit(int from) { int? p = null; foreach (var h in Hits()) { if (h < from) p = h; else break; } return p; }

        // ------------------------------------------------------------------ moving and selecting

        void MoveTo(int pos, bool extend, string suffix = "")
        {
            if (!NeedWave()) return;
            pos = Clamp(pos);
            if (extend)
            {
                int a = GetAnchor();
                ApplyState(pos, Math.Min(a, pos), Math.Max(a, pos), a);
                Say(HasSelection ? $"{Pos(pos)}{suffix}, selected {Len(Sel.LengthInSamples)}" : $"{Pos(pos)}{suffix}, no selection");
            }
            else
            {
                ApplyState(pos, pos, pos, -1);
                Say(Pos(pos) + suffix);
            }
            PlaySnippet(pos);
        }

        void MoveToHit(int direction, bool extend)
        {
            if (!NeedWave()) return;
            var all = Hits();
            int? target = direction > 0 ? NextHit(Cursor) : PreviousHit(Cursor);
            if (target == null)
            {
                if (all.Count == 0)
                    Say("No hits found. Try a higher hit sensitivity.");
                else if (direction > 0)
                    MoveTo(Length, extend, ", end, no more hits");
                else
                    MoveTo(0, extend, ", start, no earlier hits");
                return;
            }
            MoveTo(target.Value, extend, $", hit {all.IndexOf(target.Value) + 1} of {all.Count}");
        }

        void ChangeStep(int delta)
        {
            int before = StepIndex;
            StepIndex = before + delta;
            Say(StepIndex == before ? $"Step {StepText}, {(delta > 0 ? "largest" : "smallest")}" : "Step " + StepText);
        }

        void GoToSelectionEdge(bool end)
        {
            if (!NeedWave()) return;
            if (!HasSelection)
            {
                Say("No selection");
                return;
            }
            int s = Sel.StartSample, e = Sel.EndSample;
            int pos = end ? e : s;
            // The other edge stays fixed, so Shift+arrows now move this edge.
            ApplyState(pos, s, e, end ? s : e);
            Say($"Selection {(end ? "end" : "start")}, {Pos(pos)}");
            PlaySnippet(pos);
        }

        void SelectAll()
        {
            if (!NeedWave()) return;
            ApplyState(Length, 0, Length, 0);
            Say($"All selected, {WithUnit(Len(Length))}");
        }

        // ------------------------------------------------------------------ listening

        void Play(int start, int end)
        {
            var w = SourceWave;
            if (w == null || Wave == null) return;
            start = Clamp(start);
            end = Clamp(end);
            if (end <= start) return;
            w.Play(null, start, end, LoopType.None, LayerIndex);
        }

        void PlaySnippet(int pos)
        {
            double seconds = Settings.WaveEditorSnippetWhenMoving switch
            {
                WaveEditorSnippet.Short => 0.05,
                WaveEditorSnippet.Medium => 0.1,
                WaveEditorSnippet.Long => 0.25,
                _ => 0,
            };
            if (seconds > 0)
                Play(pos, pos + (int)(seconds * Rate));
        }

        void PlaySelectionOrFromCursor()
        {
            if (!NeedWave()) return;
            if (HasSelection) Play(Sel.StartSample, Sel.EndSample);
            else Play(Cursor, Length);
        }

        void Stop() => SourceWave?.Stop(null);

        void PlayLoopSeam()
        {
            if (!NeedWave()) return;
            int ls = Wave.LoopStart, le = Wave.LoopEnd;
            if (le <= ls)
            {
                Say("No loop points set. Select the loop and press Ctrl+L.");
                return;
            }
            int piece = Math.Min(Rate, le - ls);
            SourceWave?.PlaySegments(null, new[] { (le - piece, le), (ls, ls + piece) }, LayerIndex);
        }

        // ------------------------------------------------------------------ telling

        void SpeakInfo()
        {
            if (!NeedWave()) return;
            int count = Hits().Count;
            Say($"Cursor {WithUnit(Pos(Cursor))}. " +
                (HasSelection ? $"Selected {Pos(Sel.StartSample)} to {Pos(Sel.EndSample)}, length {Len(Sel.LengthInSamples)}. " : "No selection. ") +
                $"Wave {WithUnit(Len(Length))} long, {Plural(count, "hit")}. Step {StepText}.");
        }

        void SpeakLevels()
        {
            if (!NeedWave()) return;
            bool sel = HasSelection;
            var data = sel ? ReadMono(Sel.StartSample, Sel.LengthInSamples) : ReadMono(0, Length);
            var (peak, rms) = WaveAnalysis.Levels(data);
            string what = sel ? "Selection" : "Whole wave";
            if (double.IsNegativeInfinity(peak))
            {
                Say($"{what}: silent");
                return;
            }
            var c = CultureInfo.InvariantCulture;
            Say($"{what}: peak {peak.ToString("0.0", c)} dB, average {rms.ToString("0.0", c)} dB" + (peak >= -0.01 ? ", clipping" : ""));
        }

        // ------------------------------------------------------------------ chopping

        /// <summary>Free wave slots after the edited wave first, then from the start.</summary>
        List<int> FreeSlots(int needed)
        {
            var result = new List<int>();
            var waves = Vm?.Wavetable?.Waves;
            if (waves == null) return result;
            int from = SourceWave?.Index ?? -1;
            for (int pass = 0; pass < 2 && result.Count < needed; pass++)
            {
                int start = pass == 0 ? from + 1 : 0, end = pass == 0 ? waves.Count : from + 1;
                for (int i = start; i < end && result.Count < needed; i++)
                    if (waves[i] == null && !result.Contains(i))
                        result.Add(i);
            }
            return result;
        }

        int NextChopNumber(string source)
        {
            int max = 0;
            var re = new Regex("^" + Regex.Escape(source) + @" (\d+)$");
            foreach (var w in Vm?.Wavetable?.Waves ?? Enumerable.Empty<IWave>())
            {
                if (w == null) continue;
                var m = re.Match(w.Name ?? "");
                if (m.Success && int.TryParse(m.Groups[1].Value, out int n))
                    max = Math.Max(max, n);
            }
            return max + 1;
        }

        /// <summary>Names for n new pieces, or null when the user cancelled the name prompt.</summary>
        List<string> ChopNames(int n)
        {
            string source = SourceWave?.Name ?? "chop";
            int first = NextChopNumber(source);
            switch (Settings.WaveEditorChopNames)
            {
                case WaveEditorChopNames.SourcePart:
                    return Enumerable.Repeat<string>(null, n).ToList();

                case WaveEditorChopNames.AskEachTime:
                    if (n == 1)
                    {
                        var name = TextPrompt.Ask("Name of the new wave", "_Name:", $"{source} {first}");
                        return name == null ? null : new List<string> { name };
                    }
                    var baseName = TextPrompt.Ask("Names of the slices", "_Name (numbers are added):", source);
                    if (baseName == null) return null;
                    var re = new Regex("^" + Regex.Escape(baseName) + @" (\d+)$");
                    int start = baseName == source ? first : 1 + (Vm?.Wavetable?.Waves ?? Enumerable.Empty<IWave>())
                        .Where(w => w != null).Select(w => re.Match(w.Name ?? "")).Where(m => m.Success)
                        .Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
                    return Enumerable.Range(start, n).Select(i => $"{baseName} {i}").ToList();

                default:
                    return Enumerable.Range(first, n).Select(i => $"{source} {i}").ToList();
            }
        }

        static string SlotName(int slot) => (slot + 1).ToString("X2", CultureInfo.InvariantCulture);

        bool DoChop(IReadOnlyList<ChopAction.Piece> pieces)
        {
            var vm = Vm;
            if (vm?.EditContext == null) return false;
            try
            {
                vm.EditContext.ActionStack.Do(new ChopAction(vm, element.WaveformSelectionTuple, pieces));
                editVersion++;
                return true;
            }
            catch (Exception e)
            {
                Say("Could not save: " + e.Message);
                return false;
            }
        }

        /// <summary>Enter: the selection (or cursor to the next hit) becomes a new wave.</summary>
        void Chop()
        {
            if (!NeedWave()) return;
            int s, e;
            if (HasSelection)
            {
                s = Sel.StartSample;
                e = Sel.EndSample;
            }
            else
            {
                s = Cursor;
                e = NextHit(Cursor) ?? Length;
            }
            if (e <= s)
            {
                Say("Nothing to save: the cursor is at the end.");
                return;
            }

            var slots = FreeSlots(1);
            if (slots.Count == 0)
            {
                Say("No free wave slot.");
                return;
            }
            var names = ChopNames(1);
            if (names == null)
            {
                Say("Cancelled.");
                return;
            }

            int cursorBefore = Cursor;
            if (!DoChop(new[] { new ChopAction.Piece(s, e, names[0], slots[0]) }))
                return;

            string saved = $"Saved to wave {SlotName(slots[0])}, {Vm.Wavetable.Waves[slots[0]]?.Name ?? names[0]}, {WithUnit(Len(e - s))}.";

            switch (Settings.WaveEditorAfterChop)
            {
                case WaveEditorAfterChop.SelectToNextHit:
                    int next = NextHit(e) ?? Length;
                    if (next > e)
                    {
                        ApplyStateAfterEdit(e, e, next, e);
                        Say($"{saved} Next: {Pos(e)} to {Pos(next)}.");
                    }
                    else
                    {
                        ApplyStateAfterEdit(e, e, e, -1);
                        Say($"{saved} End of the wave.");
                    }
                    break;

                case WaveEditorAfterChop.CursorAtEnd:
                    ApplyStateAfterEdit(e, e, e, -1);
                    Say(saved);
                    break;

                default:
                    ApplyStateAfterEdit(cursorBefore, s, e, cursorBefore == s ? e : s);
                    Say(saved);
                    break;
            }
        }

        /// <summary>Every hit-to-hit piece (of the selection, or the whole wave) to its own new wave.</summary>
        void SliceAtHits()
        {
            if (!NeedWave()) return;
            int s = HasSelection ? Sel.StartSample : 0;
            int e = HasSelection ? Sel.EndSample : Length;
            int minLength = Rate / 100;

            var bounds = Hits().Where(h => h > s && h < e).ToList();
            // The part before the first hit only counts if there is sound in it.
            var (headPeak, _) = WaveAnalysis.Levels(ReadMono(s, (bounds.Count > 0 ? bounds[0] : e) - s));
            var (wholePeak, _) = WaveAnalysis.Levels(ReadMono(s, e - s));
            bool keepHead = !double.IsNegativeInfinity(headPeak) && headPeak > wholePeak - 40;
            if (keepHead || bounds.Count == 0) bounds.Insert(0, s);
            bounds.Add(e);

            var ranges = new List<(int Start, int End)>();
            for (int i = 0; i + 1 < bounds.Count; i++)
                if (bounds[i + 1] - bounds[i] >= minLength)
                    ranges.Add((bounds[i], bounds[i + 1]));

            if (ranges.Count < 2)
            {
                Say(ranges.Count == 0 ? "Nothing to slice." : "Only one hit found: use Enter to save it, or raise the hit sensitivity.");
                return;
            }

            var slots = FreeSlots(ranges.Count);
            if (slots.Count < ranges.Count)
            {
                Say($"{Plural(ranges.Count, "slice")} need free wave slots, but only {slots.Count} are free.");
                return;
            }
            var names = ChopNames(ranges.Count);
            if (names == null)
            {
                Say("Cancelled.");
                return;
            }

            int cursor = Cursor, selStart = Sel.StartSample, selEnd = Sel.EndSample, a = anchor;
            var pieces = ranges.Select((r, i) => new ChopAction.Piece(r.Start, r.End, names[i], slots[i])).ToList();
            if (!DoChop(pieces))
                return;

            ApplyStateAfterEdit(cursor, selStart, selEnd, a);
            bool consecutive = slots.Zip(slots.Skip(1), (x, y) => y == x + 1).All(b => b);
            Say($"Sliced into {ranges.Count} waves, " +
                (consecutive ? $"{SlotName(slots[0])} to {SlotName(slots[slots.Count - 1])}." : string.Join(", ", slots.Select(SlotName)) + "."));
        }

        // ------------------------------------------------------------------ edits (the existing waveform commands)

        enum After { Keep, CollapseToStart, WaveStart, TakeSelection, ScalePositions }

        void Edit(Func<WaveformVM, ICommand> pick, After after, Func<int, int, string> done, bool needsSelection = true)
        {
            if (!NeedWave()) return;
            var vm = Vm;
            if (vm == null) return;
            if (needsSelection && !HasSelection)
            {
                Say("Select something first: Shift with the arrows, or Ctrl+A for all.");
                return;
            }

            var param = element.WaveformSelectionTuple;
            var command = pick(vm);
            if (!command.CanExecute(param))
            {
                Say("Not available here.");
                return;
            }

            int cursor = Cursor, s = Sel.StartSample, e = Sel.EndSample, a = anchor, lengthBefore = Length, rateBefore = Rate;
            command.Execute(param);
            editVersion++;

            switch (after)
            {
                case After.CollapseToStart:
                    ApplyStateAfterEdit(s, s, s, -1);
                    break;
                case After.WaveStart:
                    ApplyStateAfterEdit(0, 0, 0, -1);
                    break;
                case After.TakeSelection:
                    int ns = Sel.StartSample, ne = Sel.EndSample;
                    ApplyStateAfterEdit(ns, ns, ne, ne);
                    break;
                case After.ScalePositions:
                    double k = Rate / (double)Math.Max(1, rateBefore);
                    ApplyStateAfterEdit((int)(cursor * k), (int)(s * k), (int)(e * k), a < 0 ? -1 : (int)(a * k));
                    break;
                default:
                    ApplyStateAfterEdit(cursor, s, e, a);
                    break;
            }

            var text = done?.Invoke(lengthBefore, e - s);
            if (!string.IsNullOrEmpty(text))
                Say(text);
        }

        string LoopModeNote()
        {
            var w = SourceWave;
            return w != null && (w.Flags & WaveFlags.Loop) == 0 ? " Loop mode is off: turn it on in the wave parameters." : "";
        }

        // ------------------------------------------------------------------ settings

        static void SetSetting(string name, object value, string spoken)
        {
            Settings.Set(name, value.ToString());
            Settings.Save();
            Say(spoken);
        }

        ViewCommand Choice<T>(string header, string settingName, T value, Func<T> current, string spoken) where T : struct, Enum =>
            new ViewCommand
            {
                Header = header,
                Execute = () => SetSetting(settingName, value, spoken),
                IsChecked = () => current().Equals(value),
            };

        // ------------------------------------------------------------------ commands

        IReadOnlyList<ViewCommand> BuildCommands()
        {
            const ModifierKeys C = ModifierKeys.Control, CS = ModifierKeys.Control | ModifierKeys.Shift, S = ModifierKeys.Shift, N = ModifierKeys.None;
            Func<bool> hasWave = () => Wave != null;
            Func<bool> hasSel = () => HasSelection;

            ViewCommand Cmd(string header, string gesture, Key key, ModifierKeys mods, Action run, Func<bool> can = null) =>
                new ViewCommand { Header = header, Gesture = gesture, Key = key, Modifiers = mods, Execute = run, CanExecute = can ?? hasWave };

            var c = CultureInfo.InvariantCulture;

            return new List<ViewCommand>
            {
                Cmd("_Play selection or from cursor", "Space", Key.Space, N, PlaySelectionOrFromCursor),
                Cmd("S_top", "Shift+Space", Key.Space, S, Stop),
                Cmd("Play the second _before the cursor", "Ctrl+J", Key.J, C, () => Play(Cursor - Rate, Cursor)),
                Cmd("Play the second _after the cursor", "Ctrl+K", Key.K, C, () => Play(Cursor, Cursor + Rate)),
                Cmd("Preview the loop _seam", "Ctrl+Shift+Space", Key.Space, CS, PlayLoopSeam),
                ViewCommand.Separator,
                Cmd("Save selection as a _new wave (chop)", "Enter", Key.Return, N, Chop),
                Cmd("Sl_ice at hits into new waves", "Ctrl+Shift+Enter", Key.Return, CS, SliceAtHits),
                ViewCommand.Separator,
                ViewCommand.Submenu("_Move and select",
                    Cmd("Next _hit", "Ctrl+Right", Key.None, N, () => MoveToHit(+1, false)),
                    Cmd("_Previous hit", "Ctrl+Left", Key.None, N, () => MoveToHit(-1, false)),
                    Cmd("Select to next hit", "Ctrl+Shift+Right", Key.None, N, () => MoveToHit(+1, true)),
                    Cmd("Go to selection _start", "Ctrl+Home", Key.None, N, () => GoToSelectionEdge(false), hasSel),
                    Cmd("Go to selection _end", "Ctrl+End", Key.None, N, () => GoToSelectionEdge(true), hasSel),
                    Cmd("Select _all", "Ctrl+A", Key.A, C, SelectAll),
                    Cmd("_Clear selection", "Escape", Key.None, N, () => ApplyState(Cursor, Cursor, Cursor, -1), hasSel),
                    ViewCommand.Separator,
                    Cmd("_Larger step", "Up", Key.None, N, () => ChangeStep(+1)),
                    Cmd("S_maller step", "Down", Key.None, N, () => ChangeStep(-1))),
                Cmd("Speak _position", "Ctrl+I", Key.I, C, SpeakInfo),
                Cmd("Speak _levels", "Ctrl+Shift+P", Key.P, CS, SpeakLevels),
                ViewCommand.Separator,
                ViewCommand.Submenu("_Edit",
                    Cmd("_Delete selection", "Delete", Key.Delete, N, () => Edit(vm => vm.DeleteEditCommand, After.CollapseToStart,
                        (before, len) => $"Deleted {Len(len)}. Wave now {WithUnit(Len(Length))}."), hasSel),
                    Cmd("_Trim to selection", "Ctrl+T", Key.T, C, () => Edit(vm => vm.TrimEditCommand, After.WaveStart,
                        (before, len) => $"Trimmed. Wave now {WithUnit(Len(Length))}."), hasSel),
                    Cmd("_Silence selection", "Ctrl+M", Key.M, C, () => Edit(vm => vm.MuteCommand, After.Keep, (b, l) => "Silenced."), hasSel),
                    Cmd("_Insert silence...", "", Key.None, N, () => Edit(vm => vm.InsertSilenceCommand, After.Keep, null, false)),
                    Cmd("_Reverse selection", "Ctrl+R", Key.R, C, () => Edit(vm => vm.ReverseEditCommand, After.Keep, (b, l) => "Reversed."), hasSel),
                    Cmd("_Phase invert selection", "", Key.None, N, () => Edit(vm => vm.PhaseInvertCommand, After.Keep, (b, l) => "Phase inverted."), hasSel),
                    Cmd("Remove _DC offset", "", Key.None, N, () => Edit(vm => vm.DCRemoveCommand, After.Keep, (b, l) => "DC offset removed."), hasSel)),
                ViewCommand.Submenu("_Volume",
                    Cmd("_Normalize selection", "Ctrl+Shift+N", Key.N, CS, () => Edit(vm => vm.NormalizeEditCommand, After.Keep, (b, l) =>
                    {
                        var (peak, _) = WaveAnalysis.Levels(ReadMono(Sel.StartSample, Sel.LengthInSamples));
                        return double.IsNegativeInfinity(peak) ? "Normalized." : $"Normalized. Peak now {peak.ToString("0.0", c)} dB.";
                    }), hasSel),
                    Cmd("_Gain...", "Ctrl+G", Key.G, C, () => Edit(vm => vm.GainEditCommand, After.Keep, null), hasSel),
                    Cmd("Fade _in", "Ctrl+Shift+I", Key.I, CS, () => Edit(vm => vm.FadeInLinearCommand, After.Keep, (b, l) => "Faded in."), hasSel),
                    Cmd("Fade _out", "Ctrl+Shift+O", Key.O, CS, () => Edit(vm => vm.FadeOutLinearCommand, After.Keep, (b, l) => "Faded out."), hasSel)),
                ViewCommand.Submenu("_Loop",
                    Cmd("_Set loop to selection", "Ctrl+L", Key.L, C, () => Edit(vm => vm.SetLoopCommand, After.Keep,
                        (b, l) => $"Loop set from {Pos(Sel.StartSample)} to {Pos(Sel.EndSample)}.{LoopModeNote()}"), hasSel),
                    Cmd("Se_lect the loop", "Ctrl+Shift+L", Key.L, CS, () => Edit(vm => vm.SelectLoopCommand, After.TakeSelection,
                        (b, l) => HasSelection ? $"Loop selected, {Pos(Sel.StartSample)} to {Pos(Sel.EndSample)}." : "No loop points set.", false)),
                    Cmd("Snap selection to _zero crossings", "Ctrl+0", Key.D0, C, () => Edit(vm => vm.SnapToZeroCrossingCommand, After.TakeSelection,
                        (b, l) => $"Snapped to zero crossings, {Pos(Sel.StartSample)} to {Pos(Sel.EndSample)}."), hasSel)),
                ViewCommand.Submenu("_Change",
                    ViewCommand.Submenu("_Resample",
                        Cmd("44100 Hz", "", Key.None, N, () => Edit(vm => vm.Resample44100Command, After.ScalePositions, (b, l) => "Resampled to 44100 hertz.", false)),
                        Cmd("48000 Hz", "", Key.None, N, () => Edit(vm => vm.Resample48000Command, After.ScalePositions, (b, l) => "Resampled to 48000 hertz.", false)),
                        Cmd("88200 Hz", "", Key.None, N, () => Edit(vm => vm.Resample88200Command, After.ScalePositions, (b, l) => "Resampled to 88200 hertz.", false)),
                        Cmd("96000 Hz", "", Key.None, N, () => Edit(vm => vm.Resample96000Command, After.ScalePositions, (b, l) => "Resampled to 96000 hertz.", false)),
                        Cmd("176400 Hz", "", Key.None, N, () => Edit(vm => vm.Resample176400Command, After.ScalePositions, (b, l) => "Resampled to 176400 hertz.", false)),
                        Cmd("192000 Hz", "", Key.None, N, () => Edit(vm => vm.Resample192000Command, After.ScalePositions, (b, l) => "Resampled to 192000 hertz.", false))),
                    Cmd("_Pitch...", "", Key.None, N, () => Edit(vm => vm.ChangePitchCommand, After.Keep, null), hasSel),
                    Cmd("_Tempo...", "", Key.None, N, () => Edit(vm => vm.ChangeTempoCommand, After.WaveStart, null, false)),
                    Cmd("R_ate...", "", Key.None, N, () => Edit(vm => vm.ChangeRateCommand, After.WaveStart, null, false)),
                    Cmd("AI _noise suppression...", "", Key.None, N, () => Edit(vm => vm.AINoiseSuppressionCommand, After.Keep, null), hasSel),
                    Cmd("Detect _BPM...", "", Key.None, N, () => Edit(vm => vm.DetectPBMCommand, After.Keep, null, false))),
                ViewCommand.Separator,
                ViewCommand.Submenu("Editor se_ttings",
                    ViewCommand.Submenu("Speak positions _in",
                        Choice("_Seconds", nameof(AccessibilitySettings.WaveEditorPositionUnit), WaveEditorUnit.Seconds, () => Settings.WaveEditorPositionUnit, "Positions in seconds"),
                        Choice("_Milliseconds", nameof(AccessibilitySettings.WaveEditorPositionUnit), WaveEditorUnit.Milliseconds, () => Settings.WaveEditorPositionUnit, "Positions in milliseconds"),
                        Choice("S_amples", nameof(AccessibilitySettings.WaveEditorPositionUnit), WaveEditorUnit.Samples, () => Settings.WaveEditorPositionUnit, "Positions in samples"),
                        Choice("_Beats and ticks", nameof(AccessibilitySettings.WaveEditorPositionUnit), WaveEditorUnit.BeatsAndTicks, () => Settings.WaveEditorPositionUnit, "Positions in beats and ticks"),
                        Choice("_Hex offset", nameof(AccessibilitySettings.WaveEditorPositionUnit), WaveEditorUnit.HexOffset, () => Settings.WaveEditorPositionUnit, "Positions as hex offset")),
                    ViewCommand.Submenu("Sni_ppet when moving",
                        Choice("_Off", nameof(AccessibilitySettings.WaveEditorSnippetWhenMoving), WaveEditorSnippet.Off, () => Settings.WaveEditorSnippetWhenMoving, "Snippets off"),
                        Choice("_Short, 50 ms", nameof(AccessibilitySettings.WaveEditorSnippetWhenMoving), WaveEditorSnippet.Short, () => Settings.WaveEditorSnippetWhenMoving, "Short snippets"),
                        Choice("_Medium, 100 ms", nameof(AccessibilitySettings.WaveEditorSnippetWhenMoving), WaveEditorSnippet.Medium, () => Settings.WaveEditorSnippetWhenMoving, "Medium snippets"),
                        Choice("_Long, 250 ms", nameof(AccessibilitySettings.WaveEditorSnippetWhenMoving), WaveEditorSnippet.Long, () => Settings.WaveEditorSnippetWhenMoving, "Long snippets")),
                    ViewCommand.Submenu("_Hit sensitivity",
                        Choice("_Low, main hits only", nameof(AccessibilitySettings.WaveEditorHitSensitivity), WaveEditorHitSensitivity.Low, () => Settings.WaveEditorHitSensitivity, "Hit sensitivity low"),
                        Choice("_Medium", nameof(AccessibilitySettings.WaveEditorHitSensitivity), WaveEditorHitSensitivity.Medium, () => Settings.WaveEditorHitSensitivity, "Hit sensitivity medium"),
                        Choice("_High, also ghost notes and hi-hats", nameof(AccessibilitySettings.WaveEditorHitSensitivity), WaveEditorHitSensitivity.High, () => Settings.WaveEditorHitSensitivity, "Hit sensitivity high")),
                    ViewCommand.Submenu("_Chop names",
                        Choice("_Source and number (amen 1)", nameof(AccessibilitySettings.WaveEditorChopNames), WaveEditorChopNames.SourceAndNumber, () => Settings.WaveEditorChopNames, "Chops named source and number"),
                        Choice("Source_part (amen_part)", nameof(AccessibilitySettings.WaveEditorChopNames), WaveEditorChopNames.SourcePart, () => Settings.WaveEditorChopNames, "Chops named source part"),
                        Choice("_Ask each time", nameof(AccessibilitySettings.WaveEditorChopNames), WaveEditorChopNames.AskEachTime, () => Settings.WaveEditorChopNames, "Ask for chop names")),
                    ViewCommand.Submenu("_After a chop",
                        Choice("Select up to the _next hit", nameof(AccessibilitySettings.WaveEditorAfterChop), WaveEditorAfterChop.SelectToNextHit, () => Settings.WaveEditorAfterChop, "After a chop, select up to the next hit"),
                        Choice("_Cursor at the end", nameof(AccessibilitySettings.WaveEditorAfterChop), WaveEditorAfterChop.CursorAtEnd, () => Settings.WaveEditorAfterChop, "After a chop, cursor at the end"),
                        Choice("_Keep the selection", nameof(AccessibilitySettings.WaveEditorAfterChop), WaveEditorAfterChop.KeepSelection, () => Settings.WaveEditorAfterChop, "After a chop, keep the selection"))),
            };
        }

        // ------------------------------------------------------------------ keys

        void Element_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            bool shift = (mods & ModifierKeys.Shift) != 0;
            bool ctrl = (mods & ModifierKeys.Control) != 0;
            bool alt = (mods & ModifierKeys.Alt) != 0;
            if (alt) return;

            switch (e.Key)
            {
                case Key.Left:
                case Key.Right:
                    int dir = e.Key == Key.Right ? 1 : -1;
                    if (ctrl) MoveToHit(dir, shift);
                    else if (NeedWave()) MoveTo(Cursor + dir * StepSamples, shift);
                    e.Handled = true;
                    return;

                case Key.PageUp:
                case Key.PageDown:
                    if (NeedWave()) MoveTo(Cursor + (e.Key == Key.PageDown ? 10 : -10) * StepSamples, shift);
                    e.Handled = true;
                    return;

                case Key.Home:
                case Key.End:
                    if (ctrl && !shift) GoToSelectionEdge(e.Key == Key.End);
                    else if (!ctrl) MoveTo(e.Key == Key.End ? Length : 0, shift);
                    e.Handled = true;
                    return;

                case Key.Up:
                case Key.Down:
                    if (!ctrl && !shift)
                    {
                        ChangeStep(e.Key == Key.Up ? +1 : -1);
                        e.Handled = true;
                    }
                    return;

                case Key.Escape:
                    if (mods != ModifierKeys.None) return;
                    if (HasSelection)
                    {
                        ApplyState(Cursor, Cursor, Cursor, -1);
                        Say("Selection cleared");
                        e.Handled = true;
                    }
                    else if (LeaveRequested != null)
                    {
                        LeaveRequested();
                        e.Handled = true;
                    }
                    return;
            }

            foreach (var c in ViewCommand.Flatten(Commands))
            {
                if (!c.Matches(e))
                    continue;
                if (c.CanExecute())
                    c.Execute();
                else if (Wave == null)
                    NeedWave();
                else
                    Say("Select something first: Shift with the arrows, Ctrl+Shift+Right to the next hit, or Ctrl+A for all.");
                e.Handled = true;
                return;
            }
        }
    }
}
