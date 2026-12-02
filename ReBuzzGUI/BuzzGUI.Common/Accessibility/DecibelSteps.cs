using System;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// Volume controls that speak and step in decibels: a step goes to the next multiple of 0.1 dB (fine),
    /// 1 dB or 6 dB (coarse); below <see cref="SilenceDb"/> is silence (amplitude 0).
    /// </summary>
    public static class DecibelSteps
    {
        public const double SilenceDb = -60;

        public static double StepDb(EnvelopeValueStep step) => step switch
        {
            EnvelopeValueStep.Fine => 0.1,
            EnvelopeValueStep.Normal => 1,
            _ => 6,
        };

        /// <summary>The amplitude one step up or down from <paramref name="amplitude"/>, at most <paramref name="maxAmplitude"/>.</summary>
        public static double Next(double amplitude, int direction, EnvelopeValueStep step, double maxAmplitude)
        {
            double stepDb = StepDb(step);
            double silence = Math.Pow(10, SilenceDb / 20);
            if (amplitude <= 0 || amplitude < silence * (1 - 1e-9))
                return direction > 0 ? Math.Min(maxAmplitude, silence) : 0;
            double units = 20 * Math.Log10(amplitude) / stepDb;
            double target = direction > 0
                ? (Math.Floor(units + 1e-6) + 1) * stepDb
                : (Math.Ceiling(units - 1e-6) - 1) * stepDb;
            // A value stored as a whole number (the mixer's 1 dB is 0.99997 dB) or just off the grid (+12.04 dB at the
            // top): the next grid step is barely a change, and sounds the same. Take one more step.
            if (Math.Abs(target - units * stepDb) < stepDb / 4)
                target += direction > 0 ? stepDb : -stepDb;
            if (target < SilenceDb - 1e-6) return 0;
            return Math.Min(maxAmplitude, Math.Pow(10, target / 20));
        }

        /// <summary>"-6 dB", "+3.5 dB", "0 dB", "silent".</summary>
        public static string Describe(double amplitude)
        {
            if (amplitude <= 0) return "silent";
            double db = 20 * Math.Log10(amplitude);
            if (db < SilenceDb - 30) return "silent";
            double shown = Math.Round(db, 1);
            if (shown == 0) shown = 0;   // no "-0"
            return (shown > 0 ? "+" : "") + EnvelopePointEditor.Number(shown, 1) + " dB";
        }
    }
}
