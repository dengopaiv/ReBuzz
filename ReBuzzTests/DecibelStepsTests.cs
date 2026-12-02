using BuzzGUI.Common.Accessibility;
using NUnit.Framework;
using System;

namespace ReBuzzTests
{
    /// <summary>dB steps of volume keys (BuzzGUI.Common.Accessibility.DecibelSteps): Audio Block envelopes, Connection Mixer.</summary>
    public class DecibelStepsTests
    {
        const double Max = 0xfffe / (double)0x4000;     // the mixer's top, +12.04 dB

        static double Db(double amplitude) => 20 * Math.Log10(amplitude);
        static double Amp(double db) => Math.Pow(10, db / 20);
        /// <summary>As the mixer stores it: a whole number, 0x4000 = 0 dB.</summary>
        static double Stored(double amplitude) => Math.Round(amplitude * 0x4000) / 0x4000;

        [Test]
        public void StepsFromTheGrid()
        {
            Assert.That(Db(DecibelSteps.Next(1.0, +1, EnvelopeValueStep.Normal, Max)), Is.EqualTo(1).Within(1e-9));
            Assert.That(Db(DecibelSteps.Next(1.0, -1, EnvelopeValueStep.Normal, Max)), Is.EqualTo(-1).Within(1e-9));
            Assert.That(Db(DecibelSteps.Next(1.0, +1, EnvelopeValueStep.Fine, Max)), Is.EqualTo(0.1).Within(1e-9));
            Assert.That(Db(DecibelSteps.Next(1.0, -1, EnvelopeValueStep.Coarse, Max)), Is.EqualTo(-6).Within(1e-9));
        }

        [Test]
        public void RepeatedStepsThroughWholeNumbersKeepMoving()
        {
            foreach (var step in new[] { EnvelopeValueStep.Fine, EnvelopeValueStep.Normal, EnvelopeValueStep.Coarse })
            {
                double stepDb = DecibelSteps.StepDb(step);
                double a = 1.0;
                for (int i = 1; i <= 2; i++)
                {
                    a = Stored(DecibelSteps.Next(a, +1, step, Max));
                    Assert.That(Db(a), Is.EqualTo(i * stepDb).Within(0.01), $"{step} up {i}");
                }
                a = 1.0;
                for (int i = 1; i <= 2; i++)
                {
                    a = Stored(DecibelSteps.Next(a, -1, step, Max));
                    Assert.That(Db(a), Is.EqualTo(-i * stepDb).Within(0.01), $"{step} down {i}");
                }
            }
        }

        [Test]
        public void DownFromJustOffTheGridIsAWholeStep()
        {
            // End puts the mixer at +12.04 dB; Page Down must reach +6 dB, not +12.0 dB.
            Assert.That(Db(DecibelSteps.Next(Max, -1, EnvelopeValueStep.Coarse, Max)), Is.EqualTo(6).Within(1e-9));
            Assert.That(Db(DecibelSteps.Next(Max, -1, EnvelopeValueStep.Normal, Max)), Is.EqualTo(11).Within(1e-9));
        }

        [Test]
        public void OffTheGridGoesToTheNearestStepBeyond()
        {
            // +2.1 dB: Page Down is 0 dB (the grid), not -6 dB.
            Assert.That(Db(DecibelSteps.Next(Amp(2.1), -1, EnvelopeValueStep.Coarse, Max)), Is.EqualTo(0).Within(1e-9));
            Assert.That(Db(DecibelSteps.Next(Amp(2.1), +1, EnvelopeValueStep.Normal, Max)), Is.EqualTo(3).Within(1e-9));
        }

        [Test]
        public void TopAndSilence()
        {
            Assert.That(DecibelSteps.Next(Max, +1, EnvelopeValueStep.Normal, Max), Is.EqualTo(Max));
            Assert.That(DecibelSteps.Next(Amp(-60), -1, EnvelopeValueStep.Normal, Max), Is.EqualTo(0));
            Assert.That(Db(DecibelSteps.Next(0, +1, EnvelopeValueStep.Normal, Max)), Is.EqualTo(-60).Within(1e-9));
            Assert.That(DecibelSteps.Describe(0), Is.EqualTo("silent"));
        }
    }
}
