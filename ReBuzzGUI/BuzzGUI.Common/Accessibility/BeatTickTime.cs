using System;
using System.Globalization;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// Seconds from a pattern's start spoken as "beat 2, tick 3" (beats counted from 1) at the song's
    /// current BPM and ticks per beat, and typed as ticks or beat:tick. Shared by the envelope editors.
    /// </summary>
    public static class BeatTickTime
    {
        public static double TicksPerSecond => Global.Buzz.BPM / 60.0 * Math.Max(1, Global.Buzz.TPB);
        public static int TicksPerBeat => Math.Max(1, Global.Buzz.TPB);

        /// <summary>One tick, in seconds.</summary>
        public static double Tick => 1.0 / TicksPerSecond;

        /// <summary>One beat, in seconds.</summary>
        public static double Beat => TicksPerBeat / TicksPerSecond;

        static string Num(double x) => EnvelopePointEditor.Number(x, 1);

        /// <summary>"beat 2, tick 3" (tick with one decimal when between ticks).</summary>
        public static string Describe(double seconds)
        {
            double ticks = seconds * TicksPerSecond;
            double rounded = Math.Round(ticks);
            if (Math.Abs(ticks - rounded) < 0.05) ticks = rounded;
            int beat = (int)Math.Floor(ticks / TicksPerBeat + 1e-9);
            double tick = ticks - beat * TicksPerBeat;
            return $"beat {beat + 1}, tick {Num(tick)}";
        }

        /// <summary>"beat 2, tick 3, tick 7 from the start".</summary>
        public static string DescribeExact(double seconds) =>
            $"{Describe(seconds)}, tick {Num(seconds * TicksPerSecond)} from the start";

        public const string EditLabel = "_Time, in ticks from the pattern start, or beat:tick:";

        public static string FormatForEdit(double seconds) => EnvelopePointEditor.Number(seconds * TicksPerSecond, 2);

        /// <summary>Ticks ("7", "6.5") or beat:tick ("2:3"), to seconds.</summary>
        public static bool TryParse(string text, out double seconds)
        {
            seconds = 0;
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
            seconds = ticks / TicksPerSecond;
            return true;
        }
    }
}
