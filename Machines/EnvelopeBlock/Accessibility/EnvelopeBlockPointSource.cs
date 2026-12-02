using BuzzGUI.Common;
using BuzzGUI.Common.Accessibility;
using BuzzGUI.Interfaces;
using System.Globalization;

namespace EnvelopeBlock
{
    /// <summary>
    /// One envelope slot of one Envelope Block pattern, seen by the keyboard envelope editor.
    /// Times are seconds from the pattern start (as the machine stores them) and are spoken as
    /// "beat 2, tick 3", counted from the pattern start, beats from 1. Values are spoken the way the
    /// target parameter describes them.
    /// </summary>
    sealed class EnvelopeBlockPointSource : IEnvelopePointSource
    {
        readonly EnvelopeBlockMachine machine;

        public EnvelopeBlockPointSource(EnvelopeBlockMachine machine, int patternIndex, int slot)
        {
            this.machine = machine;
            PatternIndex = patternIndex;
            Slot = slot;
        }

        public int PatternIndex { get; }
        public int Slot { get; }

        EnvelopeBlockMachine.PatternDataData? Pattern =>
            PatternIndex >= 0 && PatternIndex < machine.MachineState.Patterns.Length ? machine.MachineState.Patterns[PatternIndex] : null;

        EnvelopeBlockMachine.EnvelopeParameter? Envelope => Pattern?.Envelopes[Slot];

        IParameter? Parameter => Envelope != null && Envelope.MachineName != "" ? machine.GetParameter(PatternIndex, Slot) : null;

        public bool IsAvailable => Parameter != null && Envelope!.EnvelopePoints.Count >= 2;

        public string UnavailableText =>
            Pattern == null ? "This pattern no longer exists."
            : Envelope!.MachineName == "" ? $"Slot {Slot + 1} is not assigned. Enter in the slot list assigns a parameter."
            : $"Slot {Slot + 1}: parameter {Envelope.ParamName} of {Envelope.MachineName} was not found.";

        public string Title => DescribeSlot(machine, PatternIndex, Slot, false);

        /// <summary>"Slot 1, Filter, Cutoff, track 2" (track only for machines with several tracks).</summary>
        public static string DescribeSlot(EnvelopeBlockMachine machine, int patternIndex, int slot, bool withState)
        {
            var pattern = machine.MachineState.Patterns[patternIndex];
            var env = pattern?.Envelopes[slot];
            if (env == null || env.MachineName == "")
                return $"Slot {slot + 1}, unassigned";

            string text = $"Slot {slot + 1}, {env.MachineName}, {env.ParamName}";
            var par = machine.GetParameter(patternIndex, slot);
            if (par != null && par.Group.Type == ParameterGroupType.Track)
                text += $", track {env.Track}";
            if (withState)
            {
                if (!env.EnvelopeEnabled) text += ", off";
                if (env.EnvelopeCurves) text += ", curves";
                int n = env.EnvelopePoints.Count;
                text += n == 1 ? ", 1 point" : $", {n} points";
            }
            return text;
        }

        public IReadOnlyList<EnvelopePointData> GetPoints() =>
            Envelope?.EnvelopePoints.Select(p => new EnvelopePointData(p.TimeStamp, p.Value, p.Freezed)).ToList()
            ?? new List<EnvelopePointData>();

        public void SetPoints(IReadOnlyList<EnvelopePointData> points)
        {
            var env = Envelope;
            if (env == null)
                return;
            // A new list, swapped in at once: the audio thread reads the old one until then.
            var list = points.Select(p => new EnvelopePoint { TimeStamp = p.Time, Value = p.Value, Freezed = p.Frozen }).ToList();
            lock (EnvelopeBlockMachine.syncLock)
                env.EnvelopePoints = list;
            machine.UpdateSpline(PatternIndex, Slot);
            machine.EnvelopesChanged(PatternIndex);
        }

        // ------------------------------------------------------------------ time

        static double TicksPerSecond => Global.Buzz.BPM / 60.0 * Global.Buzz.TPB;
        static int TicksPerBeat => Math.Max(1, Global.Buzz.TPB);
        public double SmallTimeStep => 1.0 / TicksPerSecond;
        public double LargeTimeStep => TicksPerBeat / TicksPerSecond;

        static string Num(double x) => EnvelopePointEditor.Number(x, 1);

        public string DescribeTime(double time)
        {
            double ticks = time * TicksPerSecond;
            double rounded = Math.Round(ticks);
            if (Math.Abs(ticks - rounded) < 0.05) ticks = rounded;
            int beat = (int)Math.Floor(ticks / TicksPerBeat + 1e-9);
            double tick = ticks - beat * TicksPerBeat;
            return $"beat {beat + 1}, tick {Num(tick)}";
        }

        public string DescribeTimeExact(double time) =>
            $"{DescribeTime(time)}, tick {Num(time * TicksPerSecond)} from the start, {EnvelopePointEditor.Number(time, 3)} seconds";

        public string TimeEditLabel => "_Time, in ticks from the pattern start, or beat:tick:";

        public string FormatTimeForEdit(double time) => EnvelopePointEditor.Number(time * TicksPerSecond, 2);

        public bool TryParseTime(string text, out double time)
        {
            time = 0;
            text = text.Trim();
            var parts = text.Split(':');
            double ticks;
            if (parts.Length == 2)
            {
                if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double beat) ||
                    !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double tick) || beat < 1 || tick < 0)
                    return false;
                ticks = (beat - 1) * TicksPerBeat + tick;
            }
            else if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out ticks))
                return false;
            time = ticks / TicksPerSecond;
            return true;
        }

        // ------------------------------------------------------------------ value

        int Range => Parameter is IParameter p ? Math.Max(1, p.MaxValue - p.MinValue) : 100;

        public string DescribeValue(double value)
        {
            var par = Parameter;
            if (par == null) return EnvelopePointEditor.Number(value * 100, 1) + " percent";
            int target = machine.TargetParameterValue(par, value, Envelope!.ConvertToLogarithmic);
            string? desc = null;
            try { desc = par.DescribeValue(target); } catch { }
            if (string.IsNullOrWhiteSpace(desc)) desc = target.ToString(CultureInfo.InvariantCulture);
            return desc!.Trim();
        }

        public string ValueEditLabel
        {
            get
            {
                var par = Parameter;
                if (par == null) return "_Value:";
                string log = Envelope!.ConvertToLogarithmic ? ", before the logarithmic conversion" : "";
                return $"_Value of {par.Name}, {par.MinValue} to {par.MaxValue}{log} (hexadecimal with 0x or $):";
            }
        }

        public string FormatValueForEdit(double value)
        {
            var par = Parameter;
            if (par == null) return EnvelopePointEditor.Number(value, 4);
            return machine.GetParamValueFromDouble(par, value).ToString(CultureInfo.InvariantCulture);
        }

        public bool TryParseValue(string text, out double value)
        {
            value = 0;
            var par = Parameter;
            if (par == null) return false;
            text = text.Trim();
            int v;
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || text.StartsWith("$"))
            {
                string hex = text.StartsWith("$") ? text.Substring(1) : text.Substring(2);
                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return false;
            }
            else if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                return false;
            if (v < par.MinValue || v > par.MaxValue) return false;
            value = machine.GetParamValueFromInt(par, v);
            return true;
        }

        public double ValueStep(EnvelopeValueStep step)
        {
            int range = Range;
            double unit = 1.0 / range;
            return step switch
            {
                EnvelopeValueStep.Fine => unit,
                EnvelopeValueStep.Normal => range <= 100 ? unit : Math.Round(range / 100.0) * unit,
                _ => Math.Max(unit, Math.Round(range / 10.0) * unit),
            };
        }

        public double QuantizeValue(double value)
        {
            int range = Range;
            return Math.Max(0, Math.Min(1, Math.Round(value * range) / range));
        }

        public string PointNote(int index) => "";
    }
}
