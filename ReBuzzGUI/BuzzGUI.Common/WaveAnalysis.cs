using System;
using System.Collections.Generic;

namespace BuzzGUI.Common.DSP
{
    /// <summary>
    /// Measurements for working with samples without seeing the waveform:
    /// where the hits (attacks) are and how loud a piece is.
    /// </summary>
    public static class WaveAnalysis
    {
        /// <summary>
        /// Rise (dB within about 20 ms) that counts as a hit, and how far below the loudest hit a hit may be.
        /// Low: only the main hits. High: also ghost notes and hi-hats.
        /// </summary>
        public static (double JumpDb, double BelowLoudestDb) HitThresholds(Settings.WaveEditorHitSensitivity sensitivity) => sensitivity switch
        {
            Settings.WaveEditorHitSensitivity.Low => (12, 12),
            Settings.WaveEditorHitSensitivity.High => (6, 40),
            _ => (9, 24),
        };

        public static List<int> FindHits(float[] x, int sampleRate, Settings.WaveEditorHitSensitivity sensitivity)
        {
            var (jump, below) = HitThresholds(sensitivity);
            return FindHits(x, sampleRate, jump, below);
        }

        /// <summary>
        /// Sample positions of the hits in <paramref name="x"/> (mono), in order.
        ///
        /// The wave is measured in 5 ms steps, twice: as it is, and "brightened" (difference of neighbouring
        /// samples), where hi-hats and snares stand out and the tails of low kicks almost vanish. At each step the
        /// energy of the next 20 ms is compared with the 20 ms before it (20 ms covers a whole cycle of a low kick,
        /// so the wave's own ups and downs don't count). A hit is the step where that rise is largest, at least
        /// <paramref name="jumpDb"/>, at most <paramref name="belowLoudestDb"/> below the loudest moment, and at
        /// least 50 ms after the previous hit. Its position is moved to the start of the attack, at the zero
        /// crossing just before it.
        /// </summary>
        public static List<int> FindHits(float[] x, int sampleRate, double jumpDb, double belowLoudestDb = 40)
        {
            var hits = new List<int>();
            if (x == null || x.Length == 0 || sampleRate <= 0)
                return hits;

            int hop = Math.Max(16, sampleRate / 200);
            int n = (x.Length + hop - 1) / hop;

            var full = new double[n];
            var bright = new double[n];
            for (int f = 0; f < n; f++)
            {
                int start = f * hop, end = Math.Min(x.Length, start + hop);
                double sum = 0, sumBright = 0;
                for (int i = start; i < end; i++)
                {
                    float v = x[i];
                    sum += v * v;
                    float d = i > 0 ? v - x[i - 1] : v;
                    sumBright += d * d;
                }
                full[f] = sum;
                bright[f] = sumBright;
            }

            // Full band: 20 ms windows (a whole cycle of a low kick). Bright: 10 ms windows, so short hi-hats are
            // not averaged away and the reference is the most recent (quietest) part of a decaying tail; the
            // brightened wave has no slow cycles to smooth out.
            var (riseFull, okFull) = Rises(full, hop, WindowHops, jumpDb, belowLoudestDb);
            var (riseBright, okBright) = Rises(bright, hop, WindowHops / 2, jumpDb, belowLoudestDb);

            var rise = new double[n];
            var ok = new bool[n];
            for (int f = 0; f < n; f++)
            {
                ok[f] = okFull[f] || okBright[f];
                rise[f] = Math.Max(okFull[f] ? riseFull[f] : double.NegativeInfinity, okBright[f] ? riseBright[f] : double.NegativeInfinity);
            }

            int minGapHops = Math.Max(1, (int)Math.Round(0.05 * sampleRate / hop));
            int lastHit = -minGapHops;

            for (int f = 0; f < n; f++)
            {
                if (!ok[f] || f - lastHit < minGapHops)
                    continue;

                // The strongest rise nearby is the attack (the windows overlap neighbouring steps).
                int best = f;
                for (int g = f + 1; g < Math.Min(n, f + WindowHops); g++)
                    if (ok[g] && rise[g] > rise[best]) best = g;
                if (best != f)
                    continue;

                int pos = RefineAttack(x, f, hop);
                if (hits.Count == 0 || pos > hits[hits.Count - 1])
                    hits.Add(pos);
                lastHit = f;
            }

            return hits;
        }

        const int WindowHops = 4;

        /// <summary>For each step: rise of the next window over the previous one (dB), and whether it qualifies.</summary>
        static (double[] Rise, bool[] Ok) Rises(double[] energy, int hop, int windowHops, double jumpDb, double belowLoudestDb)
        {
            int n = energy.Length;

            // Mean energy (dB) of steps [from, from + hops); silence before the start and after the end.
            double WindowDb(int from, int hops)
            {
                double sum = 0;
                for (int f = from; f < from + hops; f++)
                    if (f >= 0 && f < n) sum += energy[f];
                return 10 * Math.Log10(sum / (hops * hop) + 1e-12);
            }

            var after = new double[n];
            double loudest = double.NegativeInfinity;
            for (int f = 0; f < n; f++)
            {
                after[f] = WindowDb(f, windowHops);
                loudest = Math.Max(loudest, after[f]);
            }

            var rise = new double[n];
            var ok = new bool[n];
            for (int f = 0; f < n; f++)
            {
                rise[f] = after[f] - WindowDb(f - windowHops, windowHops);
                ok[f] = rise[f] >= jumpDb && after[f] >= loudest - belowLoudestDb && after[f] > -100;
            }
            return (rise, ok);
        }

        /// <summary>
        /// The first sample around frame <paramref name="f"/> that rises half way from the level before the hit to
        /// its peak, moved back to the zero crossing (at most 3 ms) before it.
        /// </summary>
        static int RefineAttack(float[] x, int f, int frame)
        {
            int windowStart = Math.Max(0, (f - 2) * frame);
            int windowEnd = Math.Min(x.Length, (f + 2) * frame);

            float before = 0;
            for (int i = Math.Max(0, windowStart - frame); i < windowStart; i++)
                before = Math.Max(before, Math.Abs(x[i]));

            float top = 0;
            for (int i = windowStart; i < windowEnd; i++)
                top = Math.Max(top, Math.Abs(x[i]));

            float threshold = before + 0.5f * (top - before);
            int pos = windowStart;
            for (int i = windowStart; i < windowEnd; i++)
            {
                if (Math.Abs(x[i]) >= threshold)
                {
                    pos = i;
                    break;
                }
            }

            // Back to where the attack starts: the last sign change (or silence) before the threshold crossing.
            int limit = Math.Max(0, pos - frame * 3 / 5);
            for (int i = pos; i > limit; i--)
            {
                if (x[i - 1] == 0)
                    return i - 1;
                if ((x[i - 1] < 0) != (x[i] < 0))
                    return i;
            }
            return pos;
        }

        /// <summary>Peak and RMS level in dBFS (negative infinity for silence).</summary>
        public static (double PeakDb, double RmsDb) Levels(float[] x)
        {
            if (x == null || x.Length == 0)
                return (double.NegativeInfinity, double.NegativeInfinity);

            double sum = 0;
            float peak = 0;
            foreach (var v in x)
            {
                sum += v * v;
                float a = Math.Abs(v);
                if (a > peak) peak = a;
            }
            double rms = Math.Sqrt(sum / x.Length);
            return (peak > 0 ? 20 * Math.Log10(peak) : double.NegativeInfinity,
                    rms > 0 ? 20 * Math.Log10(rms) : double.NegativeInfinity);
        }

        /// <summary>The zero crossing nearest to <paramref name="pos"/> within <paramref name="maxDistance"/> samples, or pos.</summary>
        public static int NearestZeroCrossing(float[] x, int pos, int maxDistance)
        {
            if (x == null || x.Length < 2) return pos;
            pos = Math.Max(1, Math.Min(x.Length - 1, pos));
            for (int d = 0; d <= maxDistance; d++)
            {
                int a = pos - d, b = pos + d;
                if (a >= 1 && (x[a - 1] < 0) != (x[a] < 0)) return a;
                if (b >= 1 && b < x.Length && (x[b - 1] < 0) != (x[b] < 0)) return b;
            }
            return pos;
        }
    }
}
