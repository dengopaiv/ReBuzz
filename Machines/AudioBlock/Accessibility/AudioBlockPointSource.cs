using BuzzGUI.Common;
using BuzzGUI.Common.Accessibility;
using System.Globalization;

namespace WDE.AudioBlock
{
    /// <summary>
    /// The volume or pan envelope of one Audio Block entry (the audio of one pattern), seen by the keyboard
    /// envelope editor. Times are seconds from the start of the audio, spoken as "beat 2, tick 3" or as
    /// seconds (Settings.EnvelopeTimeInSeconds); the other unit is in the exact description (Ctrl+I).
    /// Volume is spoken in dB ("silent" at the bottom) and steps in dB; pan as "left 40%", "centre", "right 100%".
    /// The editor's values are 0..1: volume amplitude / maximum (1, or 2 in the +6 dB mode), pan / 2.
    /// </summary>
    sealed class AudioBlockPointSource : IEnvelopePointSource
    {
        const double SilenceDb = -60;   // a step down from here is silence

        readonly AudioBlock machine;

        public AudioBlockPointSource(AudioBlock machine, int blockIndex, bool pan)
        {
            this.machine = machine;
            BlockIndex = blockIndex;
            IsPan = pan;
        }

        public int BlockIndex { get; }
        public bool IsPan { get; }

        AudioBlock.AudioBlockInfo Info => machine.MachineState.AudioBlockInfoTable[BlockIndex];

        static bool InSeconds => AudioBlock.Settings.EnvelopeTimeInSeconds;

        /// <summary>The largest stored volume: 1, or 2 in the "+6 dB" mode.</summary>
        double VolumeMax => Info.VolumeEnvelopeMode == 1 ? EnvelopeLayerVolume.ENVELOPE_MODE_6DB_MAX : EnvelopeLayerVolume.ENVELOPE_MODE_0DB_MAX;

        double Scale => IsPan ? 2.0 : VolumeMax;

        public bool HasAudio => machine.GetSampleLengthInSecondsWithOffset(BlockIndex) > 0;

        public bool IsAvailable => HasAudio && Count >= 2;

        int Count => IsPan ? Info.PanEnvelopePoints.Count : Info.VolumeEnvelopePoints.Count;

        public string UnavailableText => HasAudio
            ? "The envelope has no points. Reset points in the envelope menu makes them."
            : "No audio in this pattern. Choose a wave for it in the machine's window.";

        public string Title => $"Pattern {Info.Pattern}, {(IsPan ? "pan" : "volume")} envelope";

        public IReadOnlyList<EnvelopePointData> GetPoints()
        {
            double scale = Scale;
            return IsPan
                ? Info.PanEnvelopePoints.Select(p => new EnvelopePointData(p.TimeStamp, p.Value / scale, p.Freezed)).ToList()
                : Info.VolumeEnvelopePoints.Select(p => new EnvelopePointData(p.TimeStamp, p.Value / scale, p.Freezed)).ToList();
        }

        public void SetPoints(IReadOnlyList<EnvelopePointData> points)
        {
            double scale = Scale;
            var info = Info;
            // A new list, swapped in at once under the machine's lock: the audio thread reads the old one until then.
            lock (AudioBlock.syncLock)
            {
                if (IsPan)
                    info.PanEnvelopePoints = points.Select(p => new AudioBlock.PanEnvelopePoint { TimeStamp = p.Time, Value = p.Value * scale, Freezed = p.Frozen }).ToList();
                else
                    info.VolumeEnvelopePoints = points.Select(p => new AudioBlock.VolumeEnvelopePoint { TimeStamp = p.Time, Value = p.Value * scale, Freezed = p.Frozen }).ToList();
                machine.UpdateEnvData(BlockIndex);
            }
            machine.AccessibleEnvelopesChanged(BlockIndex);
        }

        // ------------------------------------------------------------------ time

        static string Seconds(double t) => EnvelopePointEditor.Number(t, 3) + " seconds";

        public double SmallTimeStep => InSeconds ? 0.01 : BeatTickTime.Tick;
        public double LargeTimeStep => InSeconds ? 0.1 : BeatTickTime.Beat;
        public string SmallStepName => InSeconds ? "10 milliseconds" : "a tick";
        public string LargeStepName => InSeconds ? "100 milliseconds" : "a beat";

        public string DescribeTime(double time) => InSeconds ? Seconds(time) : BeatTickTime.Describe(time);

        public string DescribeTimeExact(double time) => InSeconds
            ? $"{Seconds(time)}, {BeatTickTime.DescribeExact(time)}"
            : $"{BeatTickTime.DescribeExact(time)}, {Seconds(time)}";

        public string TimeEditLabel => InSeconds ? "_Time, in seconds from the start of the audio:" : BeatTickTime.EditLabel;

        public string FormatTimeForEdit(double time) => InSeconds ? EnvelopePointEditor.Number(time, 4) : BeatTickTime.FormatForEdit(time);

        public bool TryParseTime(string text, out double time)
        {
            if (!InSeconds)
                return BeatTickTime.TryParse(text, out time);
            return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out time);
        }

        // ------------------------------------------------------------------ value

        double Decibels(double value) => 20 * Math.Log10(value * VolumeMax);

        public string DescribeValue(double value)
        {
            if (IsPan)
            {
                int pct = (int)Math.Round((value - 0.5) * 200);
                return pct == 0 ? "centre" : pct < 0 ? $"left {-pct}%" : $"right {pct}%";
            }
            if (value <= 0) return "silent";
            double db = Decibels(value);
            if (db < SilenceDb - 30) return "silent";
            double shown = Math.Round(db, 1);
            return (shown > 0 ? "+" : "") + EnvelopePointEditor.Number(shown == 0 ? 0 : shown, 1) + " dB";
        }

        public string ValueEditLabel => IsPan
            ? "_Pan, -100 (left) to 100 (right), 0 is centre:"
            : $"_Volume in dB, up to {(VolumeMax > 1 ? "+6" : "0")} (silent or -inf for silence):";

        public string FormatValueForEdit(double value)
        {
            if (IsPan) return EnvelopePointEditor.Number((value - 0.5) * 200, 1);
            return value <= 0 ? "silent" : EnvelopePointEditor.Number(Decibels(value), 2);
        }

        public bool TryParseValue(string text, out double value)
        {
            value = 0;
            text = text.Trim().Replace(',', '.');
            if (IsPan)
            {
                if (!double.TryParse(text.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double pan) || pan < -100 || pan > 100)
                    return false;
                value = pan / 200 + 0.5;
                return true;
            }
            string t = text.ToLowerInvariant();
            if (t.EndsWith("db")) t = t.Substring(0, t.Length - 2).Trim();
            if (t == "silent" || t == "-inf" || t == "inf" || t == "-∞")
                return true;
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double db))
                return false;
            value = Math.Pow(10, db / 20) / VolumeMax;
            if (value > 1 + 1e-6) return false;
            value = Math.Min(1, value);
            return true;
        }

        public double ValueStep(EnvelopeValueStep step) => step switch
        {
            EnvelopeValueStep.Fine => 0.005,
            EnvelopeValueStep.Normal => 0.025,
            _ => 0.125,
        };

        /// <summary>Volume steps in dB: 0.1, 1 or 6 dB to the next multiple; below -60 dB is silence. Pan steps evenly.</summary>
        public double? NextValue(double value, int direction, EnvelopeValueStep step)
        {
            if (IsPan) return null;
            double stepDb = step switch { EnvelopeValueStep.Fine => 0.1, EnvelopeValueStep.Normal => 1, _ => 6 };
            if (value <= 0 || Decibels(value) < SilenceDb - 1e-6)
                return direction > 0 ? Math.Min(1, Math.Pow(10, SilenceDb / 20) / VolumeMax) : 0;
            double db = Decibels(value);
            double units = db / stepDb;
            double target = direction > 0
                ? (Math.Floor(units + 1e-6) + 1) * stepDb
                : (Math.Ceiling(units - 1e-6) - 1) * stepDb;
            if (target < SilenceDb - 1e-6) return 0;
            return Math.Min(1, Math.Pow(10, target / 20) / VolumeMax);
        }

        public double QuantizeValue(double value)
        {
            value = Math.Max(0, Math.Min(1, value));
            return IsPan ? Math.Round(value * 200) / 200 : value;
        }

        public string PointNote(int index) => "";
    }
}
