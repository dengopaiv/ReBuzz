using BuzzGUI.Common.Accessibility;
using BuzzGUI.Interfaces;
using System.Globalization;

namespace BuzzGUI.EnvelopeControl
{
    /// <summary>
    /// A wave envelope (IEnvelope: points 0..65535 on both axes, one optional sustain point) seen by the
    /// keyboard envelope editor. The player machine decides how long the envelope lasts, so positions are
    /// spoken as a percentage of the envelope ("position 25%"), and values as a percentage too.
    /// </summary>
    public sealed class WaveEnvelopeSource : IEnvelopePointSource
    {
        const int MaxValue = 65535;

        readonly Func<string> title;

        public WaveEnvelopeSource(IEnvelope envelope, Func<string> title)
        {
            Envelope = envelope;
            this.title = title;
        }

        public IEnvelope Envelope { get; }
        public string Title => title();

        public bool IsAvailable => Envelope.Points.Count >= 2;
        public string UnavailableText => "The envelope has no points.";

        public IReadOnlyList<EnvelopePointData> GetPoints()
        {
            var pts = Envelope.Points;
            int sustain = Envelope.SustainPoint;
            return pts.Select((p, i) => new EnvelopePointData(p.Item1, p.Item2 / (double)MaxValue, false, i == sustain)).ToList();
        }

        public void SetPoints(IReadOnlyList<EnvelopePointData> points)
        {
            var list = new List<Tuple<int, int>>(points.Count);
            int sustain = -1;
            int last = -1;
            for (int i = 0; i < points.Count; i++)
            {
                int x = (int)Math.Round(Math.Max(0, Math.Min(MaxValue, points[i].Time)));
                if (i == 0) x = 0;
                else if (i == points.Count - 1) x = MaxValue;
                else x = Math.Min(Math.Max(x, last + 1), MaxValue - (points.Count - 1 - i));
                last = x;
                int y = (int)Math.Round(Math.Max(0, Math.Min(1, points[i].Value)) * MaxValue);
                list.Add(Tuple.Create(x, y));
                if (points[i].Marker) sustain = i;
            }
            Envelope.Update(list, sustain);
        }

        static string Percent(double fraction, int decimals = 1) => EnvelopePointEditor.Number(fraction * 100, decimals) + "%";

        public string DescribeTime(double time) => "position " + Percent(time / MaxValue);
        public string DescribeTimeExact(double time) => $"position {Percent(time / MaxValue, 2)} ({Math.Round(time)} of {MaxValue})";
        public string DescribeValue(double value) => "value " + Percent(value);

        public string TimeEditLabel => "_Position, percent of the envelope (0 to 100):";
        public string FormatTimeForEdit(double time) => EnvelopePointEditor.Number(time * 100.0 / MaxValue, 2);
        public bool TryParseTime(string text, out double time)
        {
            bool ok = TryPercent(text, out double pct);
            time = pct / 100.0 * MaxValue;
            return ok;
        }

        public string ValueEditLabel => "_Value, percent (0 to 100):";
        public string FormatValueForEdit(double value) => EnvelopePointEditor.Number(value * 100, 2);
        public bool TryParseValue(string text, out double value)
        {
            bool ok = TryPercent(text, out double pct);
            value = pct / 100.0;
            return ok;
        }

        static bool TryPercent(string text, out double pct) =>
            double.TryParse(text.Trim().TrimEnd('%').Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out pct)
            && pct >= 0 && pct <= 100;

        public string SmallStepName => "1%";
        public string LargeStepName => "10%";
        public double SmallTimeStep => MaxValue / 100.0;
        public double LargeTimeStep => MaxValue / 10.0;

        public double ValueStep(EnvelopeValueStep step) => step switch
        {
            EnvelopeValueStep.Fine => 1.0 / MaxValue,     // goes on to the next spoken tenth of a percent
            EnvelopeValueStep.Normal => 0.01,
            _ => 0.1,
        };

        public double QuantizeValue(double value) => Math.Max(0, Math.Min(1, Math.Round(value * MaxValue) / MaxValue));

        public string PointNote(int index) => "";

        /// <summary>The shape Reset gives: from 0 at the start to full at the end, no sustain.</summary>
        public static IReadOnlyList<EnvelopePointData> DefaultPoints() =>
            new[] { new EnvelopePointData(0, 0, false), new EnvelopePointData(MaxValue, 1, false) };
    }
}
