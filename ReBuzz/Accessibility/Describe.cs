using BuzzGUI.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ReBuzz.Accessibility
{
    /// <summary>
    /// Turns song objects into short, speakable descriptions.
    /// Keep the most important information first: screen reader users often move on
    /// before a long sentence has finished.
    /// </summary>
    internal static class Describe
    {
        public static string MachineType(IMachine m)
        {
            if (m.IsControlMachine) return "control machine";
            return m.DLL?.Info?.Type switch
            {
                BuzzGUI.Interfaces.MachineType.Master => "master",
                BuzzGUI.Interfaces.MachineType.Generator => "generator",
                BuzzGUI.Interfaces.MachineType.Effect => "effect",
                _ => "machine"
            };
        }

        /// <summary>"Bass, generator, Jeskola Bass 3, muted, 2 inputs, 1 output"</summary>
        public static string Machine(IMachine m)
        {
            var parts = new List<string> { m.Name, MachineType(m) };

            var dllName = m.DLL?.Name;
            if (!string.IsNullOrEmpty(dllName) && !string.Equals(dllName, m.Name, StringComparison.OrdinalIgnoreCase))
                parts.Add(dllName);

            parts.AddRange(States(m));

            parts.Add(Count(m.Inputs.Count, "input"));
            parts.Add(Count(m.Outputs.Count, "output"));

            if (m.Patterns.Count > 0)
                parts.Add(Count(m.Patterns.Count, "pattern"));

            return string.Join(", ", parts);
        }

        public static IEnumerable<string> States(IMachine m)
        {
            if (m.IsMuted) yield return "muted";
            if (m.IsSoloed) yield return "solo";
            if (m.IsBypassed) yield return "bypassed";
            if (m.DLL != null && m.DLL.IsMissing) yield return "missing plugin";
            if (m.DLL != null && m.DLL.IsCrashed) yield return "crashed";
        }

        /// <summary>Description of a connection seen from one end.</summary>
        /// <param name="incoming">true: describe as an input of the destination machine ("from X").</param>
        public static string Connection(IMachineConnection c, bool incoming)
        {
            var other = incoming ? "from " + c.Source.Name : "to " + c.Destination.Name;
            var s = other + ", volume " + Volume(c.Amp);
            if (c.HasPan)
                s += ", pan " + Pan(c.Pan);
            return s;
        }

        /// <summary>Connection amp: 0x4000 is unity gain.</summary>
        public static string Volume(int amp)
        {
            if (amp <= 0) return "silent";
            double percent = amp * 100.0 / 0x4000;
            double db = 20.0 * Math.Log10(amp / (double)0x4000);
            return $"{percent:0} percent, {db:+0.0;-0.0;0} decibels";
        }

        /// <summary>Connection pan: 0 = left, 0x4000 = center, 0x8000 = right.</summary>
        public static string Pan(int pan)
        {
            int rel = (int)Math.Round((pan - 0x4000) * 100.0 / 0x4000);
            if (rel == 0) return "center";
            return rel < 0 ? $"{-rel} percent left" : $"{rel} percent right";
        }

        public static string View(BuzzView v) => v switch
        {
            BuzzView.PatternView => "Pattern editor",
            BuzzView.MachineView => "Machine view",
            BuzzView.SequenceView => "Sequence editor",
            BuzzView.WaveTableView => "Wavetable",
            BuzzView.SongInfoView => "Song info",
            _ => v.ToString()
        };

        public static string Parameter(IParameter p, int track)
        {
            int v = p.GetValue(track);
            var desc = p.DescribeValue(v);
            var name = p.GetDisplayName(track);
            if (string.IsNullOrWhiteSpace(name)) name = p.Name;
            return string.IsNullOrWhiteSpace(desc) ? $"{name} {v}" : $"{name} {desc}";
        }

        public static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
    }
}
