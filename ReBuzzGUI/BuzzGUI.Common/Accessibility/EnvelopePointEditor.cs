using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// One envelope point: time (in the source's own unit), value 0..1, the "frozen" lock, and whether it is
    /// the envelope's one marked point (a wave envelope's sustain point).
    /// </summary>
    public readonly record struct EnvelopePointData(double Time, double Value, bool Frozen, bool Marker = false);

    /// <summary>How big a step Up/Down/Page Up/Page Down take.</summary>
    public enum EnvelopeValueStep { Fine, Normal, Coarse }

    /// <summary>
    /// What an envelope editor needs from an envelope, whatever it belongs to (an Envelope Block slot,
    /// an Audio Block volume or pan envelope, a wave envelope). Values are always 0..1; times are in
    /// whatever unit the source uses, and the source turns both into words.
    /// The first and the last point are pinned in time; there are always at least two points.
    /// </summary>
    public interface IEnvelopePointSource
    {
        /// <summary>Spoken name, e.g. "Slot 1, Filter Cutoff".</summary>
        string Title { get; }

        /// <summary>False when there is nothing to edit (an unassigned slot...).</summary>
        bool IsAvailable { get; }

        /// <summary>Said when <see cref="IsAvailable"/> is false.</summary>
        string UnavailableText { get; }

        IReadOnlyList<EnvelopePointData> GetPoints();

        /// <summary>Replaces all points (already sorted and checked) and updates whatever draws or plays them.</summary>
        void SetPoints(IReadOnlyList<EnvelopePointData> points);

        /// <summary>"beat 2, tick 3"</summary>
        string DescribeTime(double time);

        /// <summary>The time with every detail, for Ctrl+I: "beat 2, tick 3, 1.25 seconds".</summary>
        string DescribeTimeExact(double time);

        /// <summary>"1200 Hz"</summary>
        string DescribeValue(double value);

        /// <summary>Text to put in the edit box for a time, and its reverse. Return false for text that makes no sense.</summary>
        string FormatTimeForEdit(double time);
        bool TryParseTime(string text, out double time);
        string TimeEditLabel { get; }

        /// <summary>Text to put in the edit box for a value, and its reverse (value 0..1).</summary>
        string FormatValueForEdit(double value);
        bool TryParseValue(string text, out double value);
        string ValueEditLabel { get; }

        /// <summary>The small (Shift+Left/Right) and large (Ctrl+Shift+Left/Right) time grid, e.g. a tick and a beat.</summary>
        double SmallTimeStep { get; }
        double LargeTimeStep { get; }

        /// <summary>Size of one value step in 0..1.</summary>
        double ValueStep(EnvelopeValueStep step);

        /// <summary>Rounds a value to what the target can hold, so every step is heard as a change.</summary>
        double QuantizeValue(double value);

        /// <summary>Extra words for a point, e.g. "sustain". Empty for none.</summary>
        string PointNote(int index);

        /// <summary>The time steps as menus say them: "Later by a tick", "Later by 10 milliseconds".</summary>
        string SmallStepName => "a tick";
        string LargeStepName => "a beat";

        /// <summary>
        /// The value one step up or down from <paramref name="value"/>, for sources whose steps aren't even
        /// (decibels); null: even steps of <see cref="ValueStep"/>.
        /// </summary>
        double? NextValue(double value, int direction, EnvelopeValueStep step) => null;
    }

    /// <summary>
    /// A list of undoable edits. Each entry knows how to undo and redo itself and what to say.
    /// </summary>
    public sealed class EditHistory
    {
        sealed record Entry(string Description, Action Undo, Action Redo);

        readonly List<Entry> undo = new();
        readonly List<Entry> redo = new();
        const int Limit = 200;

        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;

        public void Add(string description, Action undoAction, Action redoAction)
        {
            undo.Add(new Entry(description, undoAction, redoAction));
            if (undo.Count > Limit)
                undo.RemoveAt(0);
            redo.Clear();
        }

        /// <summary>Undoes the last edit; returns what was undone, or null if nothing.</summary>
        public string? Undo()
        {
            if (undo.Count == 0) return null;
            var e = undo[^1];
            undo.RemoveAt(undo.Count - 1);
            e.Undo();
            redo.Add(e);
            return e.Description;
        }

        public string? Redo()
        {
            if (redo.Count == 0) return null;
            var e = redo[^1];
            redo.RemoveAt(redo.Count - 1);
            e.Redo();
            undo.Add(e);
            return e.Description;
        }

        public void Clear()
        {
            undo.Clear();
            redo.Clear();
        }
    }

    /// <summary>
    /// The keyboard editing of an envelope, without any user interface: a current point, moving between
    /// points, changing a point's value and time, adding, deleting, freezing, undo. Every operation returns
    /// the sentence to speak. Frozen points cannot be moved, changed or deleted; the editor says so.
    /// </summary>
    public sealed class EnvelopePointEditor
    {
        IEnvelopePointSource? source;
        int index;

        public EnvelopePointEditor(EditHistory history)
        {
            History = history;
        }

        public EditHistory History { get; }

        /// <summary>What the marked point is called ("sustain"), or null when the envelope has no marker.</summary>
        public string? MarkerName { get; set; }

        /// <summary>False for envelopes without frozen points: Ctrl+I doesn't count them.</summary>
        public bool HasFreezing { get; set; } = true;

        public IEnvelopePointSource? Source
        {
            get => source;
            set
            {
                source = value;
                index = 0;
            }
        }

        public int Index
        {
            get => index;
            set => index = Math.Max(0, Math.Min(value, Count - 1));
        }

        IReadOnlyList<EnvelopePointData> Points => source != null && source.IsAvailable ? source.GetPoints() : Array.Empty<EnvelopePointData>();

        public int Count => Points.Count;

        public bool IsAvailable => source != null && source.IsAvailable && Count > 0;

        /// <summary>Keeps the index inside the list after the envelope was changed elsewhere (mouse, undo).</summary>
        public void Revalidate() => Index = index;

        public string Unavailable => source == null ? "no envelope" : source.UnavailableText;

        // ------------------------------------------------------------------ describing

        public string DescribePoint(int i, bool withNumber = true)
        {
            if (!IsAvailable) return Unavailable;
            var pts = Points;
            i = Math.Max(0, Math.Min(i, pts.Count - 1));
            var p = pts[i];
            var parts = new List<string>();
            if (withNumber) parts.Add($"point {i + 1} of {pts.Count}");
            parts.Add(source!.DescribeTime(p.Time));
            parts.Add(source.DescribeValue(p.Value));
            string note = source.PointNote(i);
            if (!string.IsNullOrEmpty(note)) parts.Add(note);
            if (p.Marker && MarkerName != null) parts.Add(MarkerName);
            if (i == 0) parts.Add("start");
            else if (i == pts.Count - 1) parts.Add("end");
            if (p.Frozen) parts.Add("frozen");
            return string.Join(", ", parts);
        }

        public string DescribeCurrent() => DescribePoint(index);

        public string Status()
        {
            if (!IsAvailable) return Unavailable;
            var p = Points[index];
            int frozen = Points.Count(x => x.Frozen);
            string frozenText = frozen == 0 ? "no frozen points" : frozen == Count ? "all points frozen" : $"{frozen} frozen";
            string note = source!.PointNote(index);
            return $"{source.Title}. Point {index + 1} of {Count}, {source.DescribeTimeExact(p.Time)}, {source.DescribeValue(p.Value)}"
                + (string.IsNullOrEmpty(note) ? "" : ", " + note)
                + (p.Marker && MarkerName != null ? ", " + MarkerName : "")
                + (p.Frozen ? ", frozen" : "") + (HasFreezing ? $". {frozenText}." : ".")
                + (MarkerName != null && !Points.Any(x => x.Marker) ? $" No {MarkerName} point." : "");
        }

        // ------------------------------------------------------------------ moving between points

        public string MoveTo(int newIndex)
        {
            if (!IsAvailable) return Unavailable;
            int old = index;
            Index = newIndex;
            if (index == old && newIndex != old)
                return (newIndex < old ? "first point. " : "last point. ") + DescribePoint(index);
            return DescribePoint(index);
        }

        public string Next() => MoveTo(index + 1);
        public string Previous() => MoveTo(index - 1);
        public string First() => MoveTo(0);
        public string Last() => MoveTo(Count - 1);

        // ------------------------------------------------------------------ editing

        string? FrozenBlock(int i)
        {
            if (Points[i].Frozen)
                return $"Point {i + 1} is frozen. Ctrl+Space unfreezes it, Ctrl+Shift+Space unfreezes all points.";
            return null;
        }

        /// <summary>Applies new points as one undoable edit.</summary>
        void Apply(string description, List<EnvelopePointData> after, int newIndex)
        {
            var src = source!;
            var before = Points.ToList();
            int oldIndex = index;
            src.SetPoints(after);
            Index = newIndex;
            History.Add(description,
                () => { src.SetPoints(before); if (source == src) Index = oldIndex; },
                () => { src.SetPoints(after); if (source == src) Index = newIndex; });
        }

        public string ChangeValue(int direction, EnvelopeValueStep step)
        {
            if (!IsAvailable) return Unavailable;
            if (FrozenBlock(index) is string f) return f;
            var pts = Points.ToList();
            var p = pts[index];
            // Small steps go on until the spoken value changes (a parameter with 65535 steps shown in tenths
            // of a dB would otherwise say the same thing many times), so every key press is heard.
            string oldText = source!.DescribeValue(p.Value);
            double v = p.Value;
            if (source.NextValue(v, direction, step) is double custom)
                v = Math.Max(0, Math.Min(1, custom));
            else for (int n = 0; n < 200; n++)
            {
                double next = source.QuantizeValue(Math.Max(0, Math.Min(1, v + direction * source.ValueStep(step))));
                if (next == v) break;
                v = next;
                if (step == EnvelopeValueStep.Coarse || source.DescribeValue(v) != oldText) break;
            }
            if (v == p.Value)
                return (direction > 0 ? "maximum, " : "minimum, ") + source.DescribeValue(p.Value);
            pts[index] = p with { Value = v };
            Apply("value change", pts, index);
            return source.DescribeValue(v);
        }

        public string SetValueToLimit(bool max)
        {
            if (!IsAvailable) return Unavailable;
            if (FrozenBlock(index) is string f) return f;
            var pts = Points.ToList();
            var p = pts[index];
            double v = max ? 1.0 : 0.0;
            if (v == p.Value)
                return (max ? "already maximum, " : "already minimum, ") + source!.DescribeValue(v);
            pts[index] = p with { Value = v };
            Apply(max ? "set to maximum" : "set to minimum", pts, index);
            return source!.DescribeValue(v);
        }

        /// <summary>Moves the current point in time by one grid step (to the next grid line when off the grid).</summary>
        public string MoveTime(int direction, bool large)
        {
            if (!IsAvailable) return Unavailable;
            var pts = Points.ToList();
            if (index == 0 || index == pts.Count - 1)
                return (index == 0 ? "The first" : "The last") + " point stays at the " + (index == 0 ? "start." : "end.");
            if (FrozenBlock(index) is string f) return f;

            double step = large ? source!.LargeTimeStep : source!.SmallTimeStep;
            var p = pts[index];
            double target = NextGridLine(p.Time, step, direction);
            double lo = pts[index - 1].Time, hi = pts[index + 1].Time;
            if (target <= lo || target >= hi)
            {
                int neighbour = direction < 0 ? index - 1 : index + 1;
                return $"Can't pass point {neighbour + 1} at {source.DescribeTime(pts[neighbour].Time)}.";
            }
            pts[index] = p with { Time = target };
            Apply("move", pts, index);
            return source.DescribeTime(target);
        }

        static double NextGridLine(double time, double step, int direction)
        {
            if (step <= 0) return time;
            double units = time / step;
            double rounded = Math.Round(units);
            bool onGrid = Math.Abs(units - rounded) < 0.01;   // within 1% of a step (whole-number sources round)
            double n = direction > 0 ? (onGrid ? rounded + 1 : Math.Ceiling(units)) : (onGrid ? rounded - 1 : Math.Floor(units));
            return n * step;
        }

        static double Interpolate(EnvelopePointData a, EnvelopePointData b, double t)
        {
            if (b.Time <= a.Time) return a.Value;
            return a.Value + (b.Value - a.Value) * (t - a.Time) / (b.Time - a.Time);
        }

        /// <summary>
        /// Adds a point halfway to the next point (or halfway from the previous one at the end), on the small
        /// grid when a grid line fits, with the value the line already has there, so the sound doesn't change
        /// until the new point is moved.
        /// </summary>
        public string AddPoint()
        {
            if (!IsAvailable) return Unavailable;
            var pts = Points.ToList();
            int left = index < pts.Count - 1 ? index : index - 1;
            var a = pts[left];
            var b = pts[left + 1];
            double mid = (a.Time + b.Time) / 2;
            double step = source!.SmallTimeStep;
            double t = mid;
            if (step > 0)
            {
                double snapped = Math.Round(mid / step) * step;
                if (snapped > a.Time && snapped < b.Time) t = snapped;
                else
                {
                    double up = Math.Ceiling(a.Time / step + 1e-9) * step;
                    if (up > a.Time && up < b.Time) t = up;
                }
            }
            if (!(t > a.Time && t < b.Time))
                return "No room for a point here.";
            double v = Interpolate(a, b, t);
            pts.Insert(left + 1, new EnvelopePointData(t, v, false, false));
            Apply("add point", pts, left + 1);
            return "Added " + DescribePoint(left + 1);
        }

        public string DeletePoint()
        {
            if (!IsAvailable) return Unavailable;
            var pts = Points.ToList();
            if (index == 0 || index == pts.Count - 1)
                return "The " + (index == 0 ? "first" : "last") + " point can't be deleted.";
            if (FrozenBlock(index) is string f) return f;
            int deleted = index;
            pts.RemoveAt(index);
            int newIndex = Math.Min(deleted, pts.Count - 1);
            Apply("delete point", pts, newIndex);
            return $"Deleted point {deleted + 1}. Now " + DescribePoint(index);
        }

        public string ToggleFrozen()
        {
            if (!IsAvailable) return Unavailable;
            var pts = Points.ToList();
            bool frozen = !pts[index].Frozen;
            pts[index] = pts[index] with { Frozen = frozen };
            Apply(frozen ? "freeze" : "unfreeze", pts, index);
            return frozen ? $"Point {index + 1} frozen" : $"Point {index + 1} unfrozen";
        }

        public string SetAllFrozen(bool frozen)
        {
            if (!IsAvailable) return Unavailable;
            var pts = Points.ToList();
            if (pts.All(p => p.Frozen == frozen))
                return frozen ? "All points are already frozen" : "No point is frozen";
            pts = pts.Select(p => p with { Frozen = frozen }).ToList();
            Apply(frozen ? "freeze all" : "unfreeze all", pts, index);
            return frozen ? $"All {pts.Count} points frozen" : $"All {pts.Count} points unfrozen";
        }

        /// <summary>Makes the current point the marked one (sustain), or clears the marker if it already is.</summary>
        public string ToggleMarker()
        {
            if (!IsAvailable) return Unavailable;
            string name = MarkerName ?? "marker";
            var pts = Points.ToList();
            bool set = !pts[index].Marker;
            for (int i = 0; i < pts.Count; i++)
                pts[i] = pts[i] with { Marker = set && i == index };
            Apply(set ? "set " + name : "clear " + name, pts, index);
            return set ? $"Point {index + 1} is the {name} point" : $"No {name} point";
        }

        /// <summary>Turns the envelope upside down (value 1 - v). Frozen points stay.</summary>
        public string Invert()
        {
            if (!IsAvailable) return Unavailable;
            var pts = Points.Select(p => p.Frozen ? p : p with { Value = source!.QuantizeValue(1 - p.Value) }).ToList();
            Apply("invert", pts, index);
            return "Inverted. " + DescribePoint(index);
        }

        /// <summary>Reverses the envelope in time. Not possible with frozen points.</summary>
        public string Mirror()
        {
            if (!IsAvailable) return Unavailable;
            var pts = Points.ToList();
            if (pts.Any(p => p.Frozen))
                return "Frozen points can't be mirrored. Ctrl+Shift+Space unfreezes all points.";
            double start = pts[0].Time, end = pts[^1].Time;
            var mirrored = pts.Select(p => p with { Time = start + end - p.Time }).Reverse().ToList();
            Apply("mirror", mirrored, pts.Count - 1 - index);
            return "Mirrored. " + DescribePoint(index);
        }

        /// <summary>Replaces all points as one undoable edit (reset to a default shape...).</summary>
        public string Replace(string description, IReadOnlyList<EnvelopePointData> points, string spoken)
        {
            if (source == null) return Unavailable;
            Apply(description, points.ToList(), Math.Min(index, points.Count - 1));
            return spoken + " " + DescribePoint(index);
        }

        /// <summary>Sets the current point's time and value from typed text (the Enter dialog). Null text leaves a part unchanged.</summary>
        public string SetExact(string? timeText, string? valueText)
        {
            if (!IsAvailable) return Unavailable;
            if (FrozenBlock(index) is string f) return f;
            var pts = Points.ToList();
            var p = pts[index];
            double t = p.Time, v = p.Value;

            if (timeText != null && timeText.Trim() != source!.FormatTimeForEdit(p.Time))
            {
                if (index == 0 || index == pts.Count - 1)
                    return "The " + (index == 0 ? "first" : "last") + " point's time can't change.";
                if (!source.TryParseTime(timeText, out t))
                    return $"\"{timeText}\" is not a time I understand. Nothing changed.";
                double lo = pts[index - 1].Time, hi = pts[index + 1].Time;
                if (t <= lo || t >= hi)
                    return $"The time must be after {source.DescribeTime(lo)} and before {source.DescribeTime(hi)}. Nothing changed.";
            }
            if (valueText != null && valueText.Trim() != source!.FormatValueForEdit(p.Value))
            {
                if (!source.TryParseValue(valueText, out v))
                    return $"\"{valueText}\" is not a value I understand. Nothing changed.";
                v = Math.Max(0, Math.Min(1, v));
            }
            if (t == p.Time && v == p.Value)
                return "Nothing changed. " + DescribePoint(index);
            pts[index] = p with { Time = t, Value = v };
            Apply("set point", pts, index);
            return DescribePoint(index);
        }

        public string Undo()
        {
            var d = History.Undo();
            Revalidate();
            return d == null ? "Nothing to undo" : "Undid " + d + ". " + (IsAvailable ? DescribeCurrent() : "");
        }

        public string Redo()
        {
            var d = History.Redo();
            Revalidate();
            return d == null ? "Nothing to redo" : "Redid " + d + ". " + (IsAvailable ? DescribeCurrent() : "");
        }

        /// <summary>A number in the invariant culture with up to <paramref name="decimals"/> decimals and no trailing zeros.</summary>
        public static string Number(double x, int decimals = 2) =>
            Math.Round(x, decimals).ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture);
    }
}
