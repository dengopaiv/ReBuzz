using AwesomeAssertions;
using BuzzGUI.Common.DSP;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ReBuzzTests
{
    /// <summary>
    /// Hit detection drives Ctrl+Left/Right and "Slice at hits" in the waveform editor, where a
    /// screen reader user cannot see the waveform. It must find the drum hits of a loop, place them at
    /// the start of the attack, and not invent hits in decaying tails.
    /// </summary>
    public class WaveAnalysisTests
    {
        const int Rate = 44100;

        static void AddKick(float[] x, double at, float amp)
        {
            int start = (int)(at * Rate);
            for (int i = 0; i < Rate * 0.2 && start + i < x.Length; i++)
            {
                double t = (double)i / Rate;
                double freq = 50 + 100 * Math.Exp(-t * 40);             // pitch drop
                x[start + i] += (float)(amp * Math.Sin(2 * Math.PI * freq * t) * Math.Exp(-t * 15));
            }
        }

        static void AddNoiseHit(float[] x, double at, float amp, double decay, Random rng)
        {
            int start = (int)(at * Rate);
            for (int i = 0; i < Rate * 0.25 && start + i < x.Length; i++)
            {
                double t = (double)i / Rate;
                x[start + i] += (float)(amp * (rng.NextDouble() * 2 - 1) * Math.Exp(-t * decay));
            }
        }

        /// <summary>Two bars of a simple beat at 120 BPM: kicks, snares and quiet hi-hats in between.</summary>
        static (float[] Wave, double[] Loud, double[] Quiet) Beat()
        {
            var rng = new Random(7);
            var x = new float[Rate * 2];
            var loud = new List<double>();
            var quiet = new List<double>();
            for (int beat = 0; beat < 4; beat++)
            {
                double t = beat * 0.5;
                AddKick(x, t, 0.9f);
                loud.Add(t);
                AddNoiseHit(x, t + 0.25, 0.6f, 25, rng);     // snare
                loud.Add(t + 0.25);
                AddNoiseHit(x, t + 0.125, 0.12f, 120, rng);  // hi-hat
                AddNoiseHit(x, t + 0.375, 0.12f, 120, rng);
                quiet.Add(t + 0.125);
                quiet.Add(t + 0.375);
            }
            return (x, loud.OrderBy(v => v).ToArray(), quiet.OrderBy(v => v).ToArray());
        }

        [Test]
        public void FindsEveryKickAndSnareAtTheAttack()
        {
            var (x, loud, _) = Beat();

            var hits = WaveAnalysis.FindHits(x, Rate, BuzzGUI.Common.Settings.WaveEditorHitSensitivity.Medium);

            foreach (var t in loud)
            {
                int expected = (int)(t * Rate);
                hits.Should().Contain(h => Math.Abs(h - expected) <= Rate * 3 / 1000,
                    $"there is a hit at {t:0.000} s");
            }
        }

        [Test]
        public void InventsNoHitsInTails()
        {
            var (x, loud, quiet) = Beat();
            var events = loud.Concat(quiet).Select(t => (int)(t * Rate)).ToArray();

            foreach (var sensitivity in Enum.GetValues<BuzzGUI.Common.Settings.WaveEditorHitSensitivity>())
            {
                var hits = WaveAnalysis.FindHits(x, Rate, sensitivity);
                foreach (var h in hits)
                    events.Should().Contain(e => Math.Abs(h - e) <= Rate * 5 / 1000,
                        $"hit at {(double)h / Rate:0.000} s ({sensitivity}) belongs to a real event");
            }
        }

        [Test]
        public void HighSensitivityAlsoFindsTheHiHats()
        {
            var (x, _, quiet) = Beat();

            var hits = WaveAnalysis.FindHits(x, Rate, BuzzGUI.Common.Settings.WaveEditorHitSensitivity.High);

            foreach (var t in quiet)
            {
                int expected = (int)(t * Rate);
                hits.Should().Contain(h => Math.Abs(h - expected) <= Rate * 5 / 1000, $"there is a hi-hat at {t:0.000} s");
            }
        }

        [Test]
        public void LowSensitivityFindsOnlyTheMainHits()
        {
            var (x, loud, _) = Beat();

            var hits = WaveAnalysis.FindHits(x, Rate, BuzzGUI.Common.Settings.WaveEditorHitSensitivity.Low);

            hits.Should().HaveCount(loud.Length);
            foreach (var t in loud)
                hits.Should().Contain(h => Math.Abs(h - (int)(t * Rate)) <= Rate * 3 / 1000);
        }

        [Test]
        public void HitsAreInOrderAndAtLeast50MsApart()
        {
            var (x, _, _) = Beat();
            var hits = WaveAnalysis.FindHits(x, Rate, 6);
            for (int i = 1; i < hits.Count; i++)
                (hits[i] - hits[i - 1]).Should().BeGreaterThanOrEqualTo(Rate / 20 - Rate / 200);
        }

        [Test]
        public void SilenceHasNoHits()
        {
            WaveAnalysis.FindHits(new float[Rate], Rate, 9).Should().BeEmpty();
        }

        [Test]
        public void SteadyToneHasOneHitAtTheStart()
        {
            var x = Enumerable.Range(0, Rate).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / Rate))).ToArray();
            WaveAnalysis.FindHits(x, Rate, 9).Should().Equal(0);
        }

        [Test]
        public void LevelsOfAFullScaleSine()
        {
            var x = Enumerable.Range(0, Rate).Select(i => (float)Math.Sin(2 * Math.PI * 100 * i / Rate)).ToArray();
            var (peak, rms) = WaveAnalysis.Levels(x);
            peak.Should().BeApproximately(0, 0.01);
            rms.Should().BeApproximately(-3.01, 0.05);
        }
    }
}
