using BuzzGUI.Common.Accessibility;
using BuzzGUI.Interfaces;
using ReBuzz.Core;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace ReBuzz.Accessibility
{
    /// <summary>
    /// Listens to the ReBuzz core and speaks the things a sighted user would notice on screen:
    /// view changes, play/stop/record, tempo changes, machines and connections being added or removed.
    /// </summary>
    internal sealed class AccessibilityAnnouncer
    {
        readonly ReBuzzCore buzz;
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly HashSet<IMachine> watchedMachines = new();

        // Song-graph changes often come in bursts (paste, new song, template). Collect them briefly
        // and speak one summary instead of a stream of messages.
        readonly List<string> pendingGraphMessages = new();
        readonly DispatcherTimer graphTimer;

        // Tempo can be changed by dragging or by automation; only the settled value is spoken.
        readonly DispatcherTimer tempoTimer;

        bool lastPlaying;

        public AccessibilityAnnouncer(ReBuzzCore buzz)
        {
            this.buzz = buzz;

            graphTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            graphTimer.Tick += (s, e) => { graphTimer.Stop(); FlushGraphMessages(); };

            tempoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            tempoTimer.Tick += (s, e) =>
            {
                tempoTimer.Stop();
                ScreenReader.Announce($"{buzz.BPM} BPM, {buzz.TPB} ticks per beat");
            };

            lastPlaying = buzz.Playing;
            buzz.PropertyChanged += Buzz_PropertyChanged;
            buzz.OpenSong += os => dispatcher.BeginInvoke(new Action(() =>
                ScreenReader.Announce($"Opened {SongTitle()}, {Describe.Count(buzz.Song.Machines.Count, "machine")}", false)),
                DispatcherPriority.ApplicationIdle);
            buzz.SaveSong += ss => dispatcher.BeginInvoke(new Action(() =>
                ScreenReader.Announce($"Saved {SongTitle()}", false)),
                DispatcherPriority.ApplicationIdle);

            var song = buzz.Song;
            // The master machine is created and removed by ReBuzz itself (startup, new song),
            // never by the user, so it is not announced.
            song.MachineAdded += m =>
            {
                Watch(m);
                if (!IsMaster(m))
                    QueueGraphMessage($"Added {m.Name}");
            };
            song.MachineRemoved += m =>
            {
                Unwatch(m);
                if (!IsMaster(m))
                    QueueGraphMessage($"Removed {m.Name}");
            };
            song.ConnectionAdded += c => QueueGraphMessage($"Connected {c.Source.Name} to {c.Destination.Name}");
            song.ConnectionRemoved += c => QueueGraphMessage($"Disconnected {c.Source.Name} from {c.Destination.Name}");

            foreach (var m in song.Machines)
                Watch(m);

            // The scan at the start is over before there is a window to speak from.
            if (FileOps.MachineDLLScanner.LastScanProblems != null)
                dispatcher.BeginInvoke(new Action(() => ScreenReader.Announce(FileOps.MachineDLLScanner.LastScanProblems, false)), DispatcherPriority.ApplicationIdle);
        }

        static bool IsMaster(IMachine m) => m.DLL?.Info?.Type == MachineType.Master;

        string SongTitle()
        {
            var name = buzz.Song.SongName;
            return string.IsNullOrEmpty(name) ? "untitled song" : Path.GetFileNameWithoutExtension(name);
        }

        /// <summary>"Play", or for a pattern playing alone (Space in the pattern editor) "Playing pattern 03, Infector".</summary>
        string PlayText()
        {
            var solo = buzz.SoloPattern;
            if (solo == null || !solo.IsPlayingSolo || !BuzzGUI.Common.Global.AccessibilitySettings.SpeakSoloPatternName)
                return "Play";
            var machine = solo.Machine?.Name;
            return "Playing pattern " + solo.Name + (string.IsNullOrEmpty(machine) ? "" : ", " + machine);
        }

        void Buzz_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case "ActiveView":
                    // The sequence editor introduces itself when it gets focus (that happens first,
                    // and a second announcement here would cut it off).
                    if (buzz.ActiveView != BuzzView.SequenceView)
                        ScreenReader.Announce(Describe.View(buzz.ActiveView));
                    break;
                case "Playing":
                    // Only real changes: some edits stop and restart playback internally without changing it.
                    if (buzz.Playing == lastPlaying)
                        break;
                    lastPlaying = buzz.Playing;
                    ScreenReader.Announce(buzz.Playing ? PlayText() : "Stop");
                    break;
                case "Recording":
                    ScreenReader.Announce(buzz.Recording ? "Record on" : "Record off");
                    break;
                case "Looping":
                    ScreenReader.Announce(buzz.Looping ? "Loop on" : "Loop off");
                    break;
                case "BPM":
                case "TPB":
                    if (!buzz.IsLoadingSong && !buzz.Playing)
                    {
                        tempoTimer.Stop();
                        tempoTimer.Start();
                    }
                    break;
            }
        }

        // Last known mute/solo/bypass state per machine. Machines raise PropertyChanged for these
        // during creation and connection even when nothing changed; only real changes are spoken.
        readonly Dictionary<IMachine, (bool muted, bool soloed, bool bypassed)> machineStates = new();

        void Watch(IMachine m)
        {
            if (watchedMachines.Add(m))
            {
                machineStates[m] = (m.IsMuted, m.IsSoloed, m.IsBypassed);
                m.PropertyChanged += Machine_PropertyChanged;
            }
        }

        void Unwatch(IMachine m)
        {
            if (watchedMachines.Remove(m))
            {
                machineStates.Remove(m);
                m.PropertyChanged -= Machine_PropertyChanged;
            }
        }

        void Machine_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (sender is not IMachine m || !machineStates.TryGetValue(m, out var old))
                return;

            var now = (muted: m.IsMuted, soloed: m.IsSoloed, bypassed: m.IsBypassed);
            machineStates[m] = now;

            if (buzz.IsLoadingSong)
                return;

            switch (e.PropertyName)
            {
                case "IsMuted" when now.muted != old.muted:
                    ScreenReader.Announce($"{m.Name} {(now.muted ? "muted" : "unmuted")}");
                    break;
                case "IsSoloed" when now.soloed != old.soloed:
                    ScreenReader.Announce($"{m.Name} {(now.soloed ? "solo on" : "solo off")}");
                    break;
                case "IsBypassed" when now.bypassed != old.bypassed:
                    ScreenReader.Announce($"{m.Name} {(now.bypassed ? "bypassed" : "bypass off")}");
                    break;
            }
        }

        void QueueGraphMessage(string message)
        {
            if (buzz.IsLoadingSong)
                return;

            pendingGraphMessages.Add(message);
            graphTimer.Stop();
            graphTimer.Start();
        }

        void FlushGraphMessages()
        {
            if (pendingGraphMessages.Count == 0)
                return;

            string text;
            if (pendingGraphMessages.Count <= 3)
            {
                text = string.Join(". ", pendingGraphMessages);
            }
            else
            {
                int added = pendingGraphMessages.Count(s => s.StartsWith("Added "));
                int removed = pendingGraphMessages.Count(s => s.StartsWith("Removed "));
                var parts = new List<string>();
                if (added > 0) parts.Add($"{Describe.Count(added, "machine")} added");
                if (removed > 0) parts.Add($"{Describe.Count(removed, "machine")} removed");
                if (parts.Count == 0) parts.Add($"{pendingGraphMessages.Count} connection changes");
                text = string.Join(", ", parts);
            }

            pendingGraphMessages.Clear();
            ScreenReader.Announce(text, false);
        }
    }
}
