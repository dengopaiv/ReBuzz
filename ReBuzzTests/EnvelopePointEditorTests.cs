using BuzzGUI.Common.Accessibility;
using NUnit.Framework;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ReBuzzTests
{
    /// <summary>Keyboard envelope editing (BuzzGUI.Common.Accessibility.EnvelopePointEditor) on a fake envelope.</summary>
    public class EnvelopePointEditorTests
    {
        /// <summary>Times in ticks (grid 1 tick, 4 ticks per beat); values 0..1 with 100 steps.</summary>
        sealed class FakeSource : IEnvelopePointSource
        {
            public List<EnvelopePointData> Points = new();
            public string Title => "Fake";
            public bool IsAvailable => true;
            public string UnavailableText => "none";
            public IReadOnlyList<EnvelopePointData> GetPoints() => Points.ToList();
            public void SetPoints(IReadOnlyList<EnvelopePointData> points) => Points = points.ToList();
            public string DescribeTime(double time) => "t" + time.ToString(CultureInfo.InvariantCulture);
            public string DescribeTimeExact(double time) => DescribeTime(time);
            public string DescribeValue(double value) => "v" + System.Math.Round(value * 100).ToString(CultureInfo.InvariantCulture);
            public string FormatTimeForEdit(double time) => time.ToString(CultureInfo.InvariantCulture);
            public bool TryParseTime(string text, out double time) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out time);
            public string TimeEditLabel => "Time";
            public string FormatValueForEdit(double value) => System.Math.Round(value * 100).ToString(CultureInfo.InvariantCulture);
            public bool TryParseValue(string text, out double value)
            {
                bool ok = int.TryParse(text, out int v);
                value = v / 100.0;
                return ok && v >= 0 && v <= 100;
            }
            public string ValueEditLabel => "Value";
            public double SmallTimeStep => 1;
            public double LargeTimeStep => 4;
            public double ValueStep(EnvelopeValueStep step) => step == EnvelopeValueStep.Coarse ? 0.1 : 0.01;
            public double QuantizeValue(double value) => System.Math.Round(value * 100) / 100;
            public string PointNote(int index) => "";
            public System.Func<double, int, double?>? Next;
            public double? NextValue(double value, int direction, EnvelopeValueStep step) => Next?.Invoke(value, direction);
        }

        static (FakeSource, EnvelopePointEditor) Make(params (double t, double v, bool frozen)[] points)
        {
            var src = new FakeSource { Points = points.Select(p => new EnvelopePointData(p.t, p.v, p.frozen)).ToList() };
            var ed = new EnvelopePointEditor(new EditHistory()) { Source = src };
            return (src, ed);
        }

        [Test]
        public void AddPoint_GoesHalfwayOnTheGrid_WithTheLinesValue()
        {
            var (src, ed) = Make((0, 0, false), (16, 1, false));
            string said = ed.AddPoint();
            Assert.That(src.Points.Count, Is.EqualTo(3));
            Assert.That(src.Points[1].Time, Is.EqualTo(8));
            Assert.That(src.Points[1].Value, Is.EqualTo(0.5).Within(1e-9));
            Assert.That(src.Points[1].Frozen, Is.False);
            Assert.That(ed.Index, Is.EqualTo(1));
            Assert.That(said, Does.StartWith("Added point 2 of 3"));
        }

        [Test]
        public void AddPoint_OnLastPoint_GoesBeforeIt()
        {
            var (src, ed) = Make((0, 0, false), (4, 0, false));
            ed.Last();
            ed.AddPoint();
            Assert.That(src.Points.Select(p => p.Time), Is.EqualTo(new double[] { 0, 2, 4 }));
            Assert.That(ed.Index, Is.EqualTo(1));
        }

        [Test]
        public void AddPoint_WithNoRoom_SaysSo()
        {
            var (src, ed) = Make((0, 0, false), (0, 0, false));
            Assert.That(ed.AddPoint(), Does.Contain("No room"));
            Assert.That(src.Points.Count, Is.EqualTo(2));
        }

        [Test]
        public void MoveTime_KeepsEndsPinned_AndStopsAtNeighbours()
        {
            var (src, ed) = Make((0, 0, false), (2, 0.5, false), (3, 1, false));
            Assert.That(ed.MoveTime(+1, false), Does.Contain("stays at the start"));
            ed.Next();
            Assert.That(ed.MoveTime(+1, false), Does.StartWith("Can't pass point 3"));
            Assert.That(src.Points[1].Time, Is.EqualTo(2));
            Assert.That(ed.MoveTime(-1, false), Is.EqualTo("t1"));
            Assert.That(src.Points[1].Time, Is.EqualTo(1));
        }

        [Test]
        public void MoveTime_OffGrid_GoesToTheNextGridLine()
        {
            var (src, ed) = Make((0, 0, false), (2.4, 0.5, false), (8, 1, false));
            ed.Next();
            ed.MoveTime(+1, false);
            Assert.That(src.Points[1].Time, Is.EqualTo(3));
            ed.MoveTime(+1, true);
            Assert.That(src.Points[1].Time, Is.EqualTo(4));
        }

        [Test]
        public void FrozenPoint_CannotChange_UntilUnfrozen()
        {
            var (src, ed) = Make((0, 0.5, true), (4, 0.5, true));
            Assert.That(ed.ChangeValue(+1, EnvelopeValueStep.Normal), Does.Contain("frozen"));
            Assert.That(src.Points[0].Value, Is.EqualTo(0.5));
            Assert.That(ed.DescribeCurrent(), Does.EndWith("frozen"));
            ed.SetAllFrozen(false);
            Assert.That(ed.ChangeValue(+1, EnvelopeValueStep.Normal), Is.EqualTo("v51"));
            Assert.That(src.Points[0].Value, Is.EqualTo(0.51).Within(1e-9));
        }

        [Test]
        public void Value_StopsAtTheLimits()
        {
            var (src, ed) = Make((0, 0.95, false), (4, 0, false));
            ed.ChangeValue(+1, EnvelopeValueStep.Coarse);
            Assert.That(src.Points[0].Value, Is.EqualTo(1));
            Assert.That(ed.ChangeValue(+1, EnvelopeValueStep.Normal), Does.StartWith("maximum"));
            ed.SetValueToLimit(false);
            Assert.That(src.Points[0].Value, Is.EqualTo(0));
        }

        [Test]
        public void Delete_RefusesEnds_AndUndoRedoRestore()
        {
            var (src, ed) = Make((0, 0, false), (2, 0.5, false), (4, 1, false));
            Assert.That(ed.DeletePoint(), Does.Contain("can't be deleted"));
            ed.Next();
            ed.DeletePoint();
            Assert.That(src.Points.Count, Is.EqualTo(2));
            Assert.That(ed.Undo(), Does.StartWith("Undid delete point"));
            Assert.That(src.Points.Count, Is.EqualTo(3));
            Assert.That(ed.Index, Is.EqualTo(1));
            ed.Redo();
            Assert.That(src.Points.Count, Is.EqualTo(2));
            Assert.That(ed.Undo(), Does.StartWith("Undid"));
            Assert.That(ed.Undo(), Is.EqualTo("Nothing to undo"));
        }

        [Test]
        public void SetExact_ChecksTheRange()
        {
            var (src, ed) = Make((0, 0, false), (2, 0.5, false), (4, 1, false));
            ed.Next();
            Assert.That(ed.SetExact("5", "50"), Does.Contain("must be after"));
            Assert.That(ed.SetExact("abc", "50"), Does.Contain("not a time"));
            ed.SetExact("3", "75");
            Assert.That(src.Points[1].Time, Is.EqualTo(3));
            Assert.That(src.Points[1].Value, Is.EqualTo(0.75).Within(1e-9));
            ed.First();
            Assert.That(ed.SetExact(null, "20"), Does.Contain("v20"));
        }

        [Test]
        public void MovingPastTheEnds_SaysFirstOrLast()
        {
            var (_, ed) = Make((0, 0, false), (4, 1, false));
            Assert.That(ed.Previous(), Does.StartWith("first point."));
            ed.Last();
            Assert.That(ed.Next(), Does.StartWith("last point."));
        }

        [Test]
        public void Marker_MovesToTheCurrentPoint_AndClears()
        {
            var (src, ed) = Make((0, 0, false), (2, 0.5, false), (4, 1, false));
            ed.MarkerName = "sustain";
            ed.Next();
            Assert.That(ed.ToggleMarker(), Is.EqualTo("Point 2 is the sustain point"));
            Assert.That(src.Points.Select(p => p.Marker), Is.EqualTo(new[] { false, true, false }));
            Assert.That(ed.DescribeCurrent(), Does.Contain("sustain"));
            ed.Next();
            ed.ToggleMarker();
            Assert.That(src.Points.Select(p => p.Marker), Is.EqualTo(new[] { false, false, true }));
            Assert.That(ed.ToggleMarker(), Is.EqualTo("No sustain point"));
            Assert.That(src.Points.Any(p => p.Marker), Is.False);
            ed.Undo();
            Assert.That(src.Points[2].Marker, Is.True);
        }

        [Test]
        public void Invert_And_Mirror()
        {
            var (src, ed) = Make((0, 0.2, false), (1, 0.9, false), (4, 1, false));
            ed.Invert();
            Assert.That(src.Points.Select(p => p.Value), Is.EqualTo(new[] { 0.8, 0.1, 0.0 }).Within(1e-9));
            ed.Mirror();
            Assert.That(src.Points.Select(p => p.Time), Is.EqualTo(new double[] { 0, 3, 4 }));
            Assert.That(src.Points.Select(p => p.Value), Is.EqualTo(new[] { 0.0, 0.1, 0.8 }).Within(1e-9));
            ed.Undo();
            ed.Undo();
            Assert.That(src.Points.Select(p => p.Value), Is.EqualTo(new[] { 0.2, 0.9, 1.0 }).Within(1e-9));
        }

        [Test]
        public void Mirror_RefusesFrozenPoints()
        {
            var (src, ed) = Make((0, 0, true), (4, 1, false));
            Assert.That(ed.Mirror(), Does.Contain("Frozen"));
            Assert.That(src.Points[0].Value, Is.EqualTo(0));
        }

        [Test]
        public void NextValue_TakesOverTheSteps()
        {
            var (src, ed) = Make((0, 0, false), (4, 1, false));
            src.Next = (v, dir) => dir > 0 ? (v <= 0 ? 0.001 : v * 2) : 0;
            ed.ChangeValue(+1, EnvelopeValueStep.Normal);
            Assert.That(src.Points[0].Value, Is.EqualTo(0.001).Within(1e-12));
            ed.ChangeValue(+1, EnvelopeValueStep.Normal);
            Assert.That(src.Points[0].Value, Is.EqualTo(0.002).Within(1e-12));
            ed.ChangeValue(-1, EnvelopeValueStep.Normal);
            Assert.That(src.Points[0].Value, Is.EqualTo(0));
            Assert.That(ed.ChangeValue(-1, EnvelopeValueStep.Normal), Does.StartWith("minimum"));
        }

        [Test]
        public void Replace_IsOneUndoableEdit()
        {
            var (src, ed) = Make((0, 0.3, false), (1, 0.5, false), (2, 0.7, false), (4, 1, false));
            ed.Last();
            ed.Replace("reset", new[] { new EnvelopePointData(0, 0, false), new EnvelopePointData(4, 1, false) }, "Reset.");
            Assert.That(src.Points.Count, Is.EqualTo(2));
            Assert.That(ed.Index, Is.EqualTo(1));
            ed.Undo();
            Assert.That(src.Points.Count, Is.EqualTo(4));
        }
    }
}
